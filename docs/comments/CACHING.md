# Caching and comments: why not now, when, and how

Status: **comments are deliberately not cached**. This document explains why, which signals would change that, and how we would do it.

## What the project caches today

The API already uses Redis through `IDistributedCache` (`ICacheService`), cache-aside with a 5-minute default expiry:

| Key | Data | Invalidated by |
|---|---|---|
| `team-members:{teamId}` | Members of a team | Adding a team member |
| `sprints-by-team:{teamId}` | Sprint list of a team | Creating/updating a sprint, creating/deleting a task |

Comments do not use it.

## Why comments are not cached

1. **The database query is already cheap.** Reading a page is one index seek on `IX_TaskComments_TaskId_CreatedAtUtc_Id` plus a join to `Users` for the author name, returning `PageSize + 1` rows (11 by default). A Redis round trip costs about as much as that query; we would add a network hop and complexity for no measured gain.
2. **The response is per viewer.** `canEdit` / `canDelete` depend on who asks. Caching whole responses would need one key per user, which is useless, or splitting cached data from per-request flags (see below).
3. **Read-your-writes.** The author expects their comment on screen right after posting, and the "Comment deleted" placeholder right after deleting. With a cache, every add, edit and delete must invalidate correctly. A missed invalidation shows the user stale data, the worst kind of bug for a discussion feature.
4. **Pages move.** Paging is by keyset (`before` cursor). The newest page changes with every new comment. Older pages change on edits and deletes. Invalidation would have to touch "all pages of this task".
5. **Writes are frequent compared to reads of one thread.** A discussion is read by a handful of teammates, and each of them may also write. That is a poor hit-ratio profile.
6. **Access rules first.** Any cache must sit *after* `ITaskAccessGuard`. The access check itself reads the task and the user's team, so a cache would only save the comment query, not the whole request.

Conclusion: caching would add moving parts and a new class of bugs (stale threads) to make a fast query slightly faster. Not worth it without measurements.

## Signals that would change the decision

Measure first: Application Insights or OpenTelemetry for endpoint p95, and SQL Server Query Store for the comment queries. Consider caching when, for example:

- `GET /api/sprints/{id}/board` (which runs the grouped comment-count query) is called many times per second, and the count query shows up in Query Store as a top consumer.
- p95 of `GET .../comments` exceeds about 100 ms and the time is in SQL, not in auth or serialization.
- Database CPU or IO is the bottleneck and scaling the database is more expensive than running a cache.

## What to do first: fix it in the database

Most likely the first hot spot is the **board comment count** (`COUNT ... WHERE TaskId IN (...) AND IsDeleted = 0 GROUP BY TaskId`). The current index has `TaskId` first, but `IsDeleted` is not in it, so SQL Server does key lookups. In order of preference:

1. **A filtered index for active comments:** `CREATE INDEX IX_TaskComments_Active_TaskId ON TaskComments(TaskId) WHERE IsDeleted = 0`. The count becomes an index-only scan. It's cheap and has no consistency risk.
2. **A denormalized counter:** add `SprintTasks.CommentCount`, updated in the **same transaction** as the comment insert or delete with an atomic `UPDATE SprintTasks SET CommentCount = CommentCount + 1 WHERE Id = @id`. Reads become free, and it can't drift from the comments, because both commit together. The cost: every comment write also locks the task row briefly, and a one-off backfill is needed.

Only if that is not enough, add a cache.

## If we cache: proposed implementation

### 1. Newest page per task (the only page worth caching)

- **What:** the viewer-neutral data of the newest page: ids, author id and name, body (null if deleted), dates, isDeleted, rowVersion. `canEdit` / `canDelete` are computed per request from `authorId == me` and `isAdmin`, exactly as `CommentMapper` does today.
- **Key with a version:**
  - `comments:{taskId}:v` holds a counter, increased with `INCR` on every add, edit and delete.
  - The page is stored under `comments:{taskId}:newest:{version}`.
  - A read gets the version, then the page. A write only increases the version, so old keys simply stop being read and expire through their TTL. This avoids the race where a reader re-fills the cache with stale data right after a writer deleted the key.
- **When:** increase the version **after** the transaction commits, never before.
- **Expiry:** a short TTL (1–5 minutes) limits staleness if an invalidation is lost, for example when Redis is briefly unreachable.
- **Stampede:** if many readers miss at the same time, only one should rebuild the page (a per-key `SemaphoreSlim` in-process, or `HybridCache`'s single-flight; check its package support for .NET 8 before choosing it).
- **Redis down:** treat it as a cache miss and read from SQL; never fail the request.
- **Older pages:** read from SQL (rarely read; keyset queries are cheap).

### 2. Board comment counts

- A Redis hash per sprint, `comment-counts:{sprintId}` with `taskId → count`.
- Either invalidate it (delete the key) after a comment write, or keep it current with `HINCRBY` after commit. `HINCRBY` is faster but can drift if an update is lost, so use a TTL and rebuild from SQL.
- The denormalized column above makes this unnecessary in most cases.

### 3. HTTP caching (complementary)

- Return an `ETag` for the newest page, for example from the task's comment version, and answer `If-None-Match` with `304 Not Modified`. That saves bandwidth and serialization, not the database query, unless the version itself is cached.

## Alternatives considered

| Option | Pros | Cons |
|---|---|---|
| **No cache + good indexes** (current) | Always consistent, simplest | Every read hits SQL |
| **Filtered index / denormalized count** | Consistent, cheap, transactional | Schema change; counter adds a row lock per comment write |
| **Redis cache-aside, versioned keys** (proposed if needed) | Shared across instances, reuses existing Redis | Invalidation logic, eventual staleness, one more dependency in the read path |
| **In-memory cache per instance** (`IMemoryCache`) | Fastest, no network | Each instance has its own copy; invalidation across instances needs a backplane; inconsistent between instances |
| **HybridCache** (in-memory L1 + Redis L2) | Fast reads plus shared invalidation, stampede protection | Newer library; same invalidation design still needed |
| **Read replica** for list queries | Offloads reads with no cache logic | Replica lag also breaks read-your-writes; extra cost |
| **Materialized thread in a document store** (Cosmos DB / MongoDB, one document per task) | One read per thread, scales horizontally | Second source of truth to keep in sync (outbox); large threads hit document size limits; overkill here |
