# Task Comments: Design

## User story
As a team member, I want to discuss work directly on a task so that context ("blocked by…", "PR is up", "can you review?") lives next to the work instead of being lost in chat.

## Scope (MVP)
- A comment thread in the task details dialog: list, add, edit (own), delete (own; Admin can delete any).
- A comment count on board cards, so discussion is visible without opening every card.
- Settings endpoint so the UI knows the configured limits.

## Out of scope
Unread markers, rich text, attachments, reactions, threaded replies, and the next steps below.

### Next steps, in the order I would consider them
- **Rate limiting:** limit comment writes per user with ASP.NET Core's built-in limiter.
- **Notifications and @mentions:** tell the assignee, the creator and people in the thread. The event is saved in the same transaction as the comment (outbox) and delivered in the background, so a failed email never loses or slows down a comment.
- **Real-time updates:** push new comments to open tasks with SignalR. The REST API stays the source of truth, so a dropped connection only means a refresh.
- **Activity history:** a timeline of who changed what on a task, including earlier versions of edited comments.

## Decisions

### Access
- **Read and add:** Admin, or a member of the team that owns the task's sprint. Anyone else gets **404**, so we don't reveal that the task exists.
- **Edit:** the author only (**403** otherwise). Admins can't edit other people's words: the comment would show the author's name on text they didn't write.
- **Delete:** the author or an Admin, for moderation.
- Comments are allowed on Done tasks and past sprints: discussion often continues after the work is done.
- A user who moves to another team keeps their comments (still shown with their name), but loses access to the old team's tasks.

### Content
- Plain text, trimmed, must not be empty. Rendered as text, never HTML (no XSS).
- **Max length:** `Comments:MaxLength`, default 2000. Configurable only **downwards** (1–2000), because the DB column is `nvarchar(2000)`. The value is checked at startup, and the app won't start with an invalid one.
- **Edit:** no time limit and no edit history. The comment gets an `EditedAtUtc` and the UI shows "edited".
  - `EditedAtUtc` is separate from the technical `UpdatedAtUtc`, which the audit interceptor also sets on soft delete.
- Adding a comment does **not** change the task's `UpdatedAtUtc`. "Updated" means the task itself changed.

### Delete
- **Soft delete:** `IsDeleted`, `DeletedAtUtc`, `DeletedByUserId`. The text stays in the DB for audit only.
  - The API **never** returns the text of a deleted comment.
  - The thread shows a "Comment deleted" placeholder, so the conversation still makes sense.
  - That is why deleted rows are filtered explicitly, not by a global query filter: the list still needs the placeholders.
- The comment count on cards excludes deleted comments.
- **Deleting a task** cascades to its comments in the DB. The confirmation dialog warns: "This will also delete N comments".

### Paging
- `Comments:PageSize`, default 10 (allowed 1–100).
- The UI loads the newest page and shows it oldest-first, with a "Load earlier comments" button.
- The cursor is the last comment's `(CreatedAtUtc, Id)`. Offset paging would skip or duplicate rows while new comments arrive.
- **Deleted placeholders count towards the page size**, so a page of 10 with 3 deleted comments shows 7 real ones. This is deliberate:
  - We expect few deleted comments, and the rest of the thread is one "Load earlier comments" click away.
  - Counting only visible comments would make the page size unpredictable: the cursor would have to move past every deleted row until it found enough visible ones, so a long run of deleted comments would all land in one page. That needs a cap on total rows, and with a cap a page can come up short again.
  - It also adds an edge case: when only deleted comments are left, "Load earlier comments" would load nothing but placeholders.
  - If deletes become common, count only visible comments and cap the total rows per page.

### Reliability
- **Duplicate submits** (double click, a retry after a timeout):
  - The client sends an `Idempotency-Key` header (a UUID) with each new comment, and reuses it on retry.
  - It's stored as `ClientRequestId`, with a unique index on `(AuthorId, ClientRequestId)`.
  - A replay, or the loser of a race on the unique index, gets the original comment back.
  - We chose a DB constraint over Redis because it's atomic with the insert and survives a Redis outage.
- **Concurrent edits** (two tabs, laptop and phone):
  - Optimistic concurrency with a SQL Server `rowversion`. The client sends back the version it last saw. A stale edit or delete gets **409**, and the UI asks the user to reload.
  - Conflicts are rare (only the author edits), so checking is cheaper than locking.
  - An expired session (JWT) gets **401**, and the user logs in again.

### Settings
- `GET /api/settings/ui` (login required) → `{ "comments": { "maxLength": 2000, "pageSize": 10 } }`.
  - It's grouped by UI area so more settings can be added later.
- The UI keeps hard-coded fallbacks (2000 / 10) in case the call fails. The server always enforces the real limits.

### Not cached (deliberately)
Comments are read when a task is opened, and the author expects to see their comment immediately. The query is cheap with the `(TaskId, CreatedAtUtc)` index, while caching would need invalidation on every write and for every page.

## API
| Method | Route | Result |
|---|---|---|
| GET | `/api/tasks/{taskId}/comments?before={cursor}` | 200 `{ items, nextCursor }` · 404 |
| POST | `/api/tasks/{taskId}/comments` (header `Idempotency-Key`) | 201 · 400 · 404 |
| PUT | `/api/tasks/{taskId}/comments/{id}` `{ body, rowVersion }` | 200 · 400 · 403 · 404 · 409 |
| DELETE | `/api/tasks/{taskId}/comments/{id}?rowVersion=` | 204 · 403 · 404 · 409 |
| GET | `/api/settings/ui` | 200 |

## Data
`TaskComments`:
- `Id`, `TaskId` (FK → SprintTasks, **cascade**), `AuthorId` (FK → Users, **no action**), `Body nvarchar(2000)`
- `ClientRequestId uniqueidentifier null`, `CreatedAtUtc`, `UpdatedAtUtc`, `EditedAtUtc`
- `IsDeleted bit`, `DeletedAtUtc`, `DeletedByUserId`, `RowVersion rowversion`

Indexes:
- `(TaskId, CreatedAtUtc, Id)`
- unique `(AuthorId, ClientRequestId)` where `ClientRequestId IS NOT NULL`

The migration only adds a new table, so it's backwards compatible: the old code ignores the table, and the migration can be deployed before the code.
