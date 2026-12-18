# Next step: Task activity history

Status: **proposal, not built**. The MVP keeps only the current state:
- A comment shows "(edited)", but there is no edit history.
- A deleted comment keeps its text in the database for audit, but the API never shows it.
- A task has `CreatedAtUtc` / `UpdatedAtUtc`, but not *what* changed or *when it moved* between statuses.

## Goal

A timeline on the task that answers "what happened here?":

- Task created; title, description, assignee or status changed (who, when, from → to).
- Comment added, edited or deleted (who, when). Never the deleted text.
- Optional, Admin only: earlier versions of an edited comment, for audit.

Status changes with timestamps also give **time spent in each status** and cycle time. That is useful later for sprint insights, but out of scope here.

## Proposed design: domain events into an append-only table

```
Command handler changes an entity
   └─ entity records a domain event, for example
      TaskStatusChanged(taskId, from, to, actorId)

SaveChanges (one transaction)
   ├─ UPDATE SprintTasks ...
   └─ ActivityInterceptor turns the collected domain events into INSERT TaskActivities rows
```

- **Same transaction:** history can never disagree with the data. No change without a history row, and no history row without a change.
- **Append-only:** rows are never updated. Corrections are new rows.
- The project already has a `SaveChanges` interceptor (`AuditableEntityInterceptor`, which sets timestamps). The activity interceptor sits next to it.
- These domain events are the **same events** the notifications outbox needs (`NOTIFICATIONS.md`). One mechanism produces both history rows and outbox rows, so the two features share most of the work.
- **The actor:** taken from `ICurrentUserService` inside the interceptor, so handlers don't have to pass it around.

## Data

```sql
TaskActivities (
  Id             uniqueidentifier PK,
  TaskId         uniqueidentifier NOT NULL,        -- no FK cascade: see "Task deletion"
  ActorId        uniqueidentifier NOT NULL,
  Type           tinyint NOT NULL,                 -- TaskCreated, TitleChanged, DescriptionChanged,
                                                   -- AssigneeChanged, StatusChanged,
                                                   -- CommentAdded, CommentEdited, CommentDeleted
  OldValue       nvarchar(400) NULL,               -- small values only: status, assignee id, title
  NewValue       nvarchar(400) NULL,
  CommentId      uniqueidentifier NULL,
  OccurredAtUtc  datetime2 NOT NULL
)
INDEX IX_TaskActivities_Task (TaskId, OccurredAtUtc DESC, Id)

-- Optional: earlier versions of edited comments (audit, Admin only)
TaskCommentRevisions (
  Id           uniqueidentifier PK,
  CommentId    uniqueidentifier FK -> TaskComments ON DELETE CASCADE,
  Body         nvarchar(2000) NOT NULL,            -- the text BEFORE the edit
  EditedAtUtc  datetime2 NOT NULL,
  EditedById   uniqueidentifier NOT NULL
)
INDEX IX_TaskCommentRevisions_Comment (CommentId, EditedAtUtc)
```

- Long fields (description) store only "changed", not the text. Otherwise the history table duplicates the largest column on every edit; add a separate revisions table later if needed.
- Comment events store the `CommentId`, **not the text**. A deleted comment's text therefore never appears in the timeline; it stays only in `TaskComments.Body` for audit, as today.

## API

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/tasks/{taskId}/activity?before={cursor}` | Timeline, newest first, keyset paging like comments |
| GET | `/api/tasks/{taskId}/comments/{commentId}/revisions` | Earlier versions (Admin only; 403 otherwise) |

- The same `ITaskAccessGuard`: Admin, or a member of the sprint's team; 404 otherwise.
- The response resolves names (actor, assignee from/to) at read time, so renamed users show their current name.
- Users who have left the team show as former members. Their history stays.

### UI

An "Activity" tab next to "Comments" in the task dialog to start with. A single merged timeline (comments + events, like GitHub issues) is nicer. It can be built later, either on the client by merging two cursors, or on the server with a `UNION` query. It's more complex to page correctly, so it is not the first version.

## Task deletion: a decision for the product owner

Today, deleting a task cascades to its comments. For history there are two options:

1. **Delete history with the task** (FK with cascade): consistent with how comments behave now; no orphan rows.
2. **Keep history after deletion** (no FK, as in the table above): an audit trail of "task X was deleted by Y" survives. Only Admins could read it, since the task's sprint and team may be gone.

This depends on audit requirements, so it is open.

## Retention

- Keep activity as long as the task exists (or for N years for audit).
- Revisions of comments may contain text the author wanted gone. Consider deleting revisions when the comment is deleted, or after N days, and get a product or legal decision for GDPR-style erasure requests.

## Existing tasks

History starts when the feature ships. The UI shows "History is available from <date>". Backfill is not possible: past changes were never recorded. `CreatedAtUtc` could seed a `TaskCreated` row.

## Alternatives considered

| Option | Pros | Cons | When |
|---|---|---|---|
| **Domain events → `TaskActivities`** (proposed) | Meaningful events, written in the same transaction, renders well, shares the outbox mechanism | Each change type needs an event; forgetting one leaves a gap (functional tests catch it) | Product-facing timeline |
| **Generic EF audit interceptor** (all property changes as JSON) | Automatic, nothing forgotten | Noisy (technical fields), hard to show to users, large rows | Pure compliance audit |
| **SQL Server temporal tables** on `SprintTasks` / `TaskComments` | No app code, full row history, `FOR SYSTEM_TIME AS OF` queries | No "who" unless every row carries `ModifiedBy`; hard to turn into a readable timeline; history grows with every update | Audit / "what did it look like on date X" |
| **Change Data Capture → stream** (Debezium, Kafka) | Captures everything, feeds other systems | Infrastructure heavy; row-level, no intent | Data platform / analytics |
| **Event sourcing** (task state derived from its events) | History is the model; perfect audit and replay | Big redesign of the domain and reads; projections, versioning | When history *is* the product |
| **Append-only log in a NoSQL / search store** (Cosmos DB, Elasticsearch) | Scales to very high volume, full-text search over activity | Second store to secure and keep in sync (via outbox) | Large organisations, cross-project activity feeds |

## Rough effort

- Domain events, interceptor, `TaskActivities`, endpoint, Activity tab, tests: about 2–3 days.
- Comment revisions with Admin view: about 1 day.
