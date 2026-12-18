# Next step: Notifications for comments

Status: **proposal, not built**. The MVP has no notifications. People see new comments when they open a task, and the board card shows a comment count.

## Goal

Tell the right people when a discussion moves, without them checking every card:

- A comment is added on a task I am **assigned to**, **created**, or **commented on** (I am "watching" it).
- Someone **@mentions** me in a comment.
- In-app first (a bell with an unread count); email as a second channel, ideally as a digest.

Rules:
- Never notify the author about their own comment.
- Only notify people who can still see the task (same rule as the API: Admin, or a member of the sprint's team). Team membership can change between the comment and the delivery, so check again when sending.
- If the comment is deleted before the notification is sent, skip it. If it was already sent, the link opens the "Comment deleted" placeholder.
- Notifications link to the task. They never copy the full comment text into email, so deleted or edited text does not live on in inboxes. A short preview in the in-app list is fine.

## Why it is not in the MVP

It needs a reliable way to run work **after** the comment is saved: recipient lookup, email sending, and later real-time push. That is a separate piece of infrastructure (see "Delivery" below). Building it half-way, for example sending email inside the HTTP request, would make adding a comment slow and fragile.

## Delivery: transactional outbox

The core problem is the **dual write**: the comment goes to SQL Server, and the "comment added" event has to reach something else. If we save the comment and then publish, a crash in between loses the event. If we publish first and the save fails, we notify about a comment that does not exist.

Proposed flow:

```
POST /comments ──► SaveChanges (one transaction)
                   ├─ INSERT TaskComments
                   └─ INSERT OutboxMessages (type = CommentAdded, payload = ids)

OutboxDispatcher (BackgroundService, polls every few seconds)
   ├─ claims unprocessed rows (UPDATE ... OUTPUT with READPAST, so instances don't take the same rows)
   ├─ hands each to its handler(s)
   └─ marks it processed, or records the error and retries with backoff

CommentAddedHandler
   ├─ recipients = watchers + mentioned users − author, filtered by access
   ├─ INSERT Notifications (unique per recipient + event: safe to run twice)
   ├─ enqueue email (if the user's preferences allow it)
   └─ (later) push to SignalR, see REALTIME_SIGNALR.md
```

- **At-least-once delivery.** A handler can run twice, for example after a crash right before marking the row processed. So every handler must be idempotent; the unique index `(RecipientId, EventId)` makes inserting notifications idempotent.
- The comment handlers would add the outbox row. Better: the entity raises a domain event (`CommentAdded`) and a `SaveChanges` interceptor turns domain events into outbox rows. This way no handler can forget.
- **Poison messages:** after N attempts (for example 10), mark the row failed and alert. Don't retry it forever.
- **Clean-up job:** delete processed rows older than 7 days.

## Data

```sql
-- Events written in the same transaction as the change
OutboxMessages (
  Id              uniqueidentifier PK,
  Type            nvarchar(200)  NOT NULL,      -- "CommentAdded", "CommentEdited", ...
  Payload         nvarchar(max)  NOT NULL,      -- JSON: { taskId, commentId, actorId, mentionedUserIds }
  OccurredAtUtc   datetime2      NOT NULL,
  ProcessedAtUtc  datetime2      NULL,
  Attempts        int            NOT NULL DEFAULT 0,
  LastError       nvarchar(2000) NULL
)
INDEX IX_Outbox_Unprocessed (OccurredAtUtc) WHERE ProcessedAtUtc IS NULL

-- Who follows a task. Rows are added automatically (assigned, created, commented) or by the user.
TaskWatchers (
  TaskId     uniqueidentifier FK -> SprintTasks ON DELETE CASCADE,
  UserId     uniqueidentifier FK -> Users,
  Reason     tinyint  NOT NULL,                 -- Assignee, Creator, Commenter, Manual
  CreatedAtUtc datetime2 NOT NULL,
  PRIMARY KEY (TaskId, UserId)
)

-- Mentions are stored, not re-parsed, so an edit can tell which mentions are new
CommentMentions (
  CommentId  uniqueidentifier FK -> TaskComments ON DELETE CASCADE,
  UserId     uniqueidentifier FK -> Users,
  PRIMARY KEY (CommentId, UserId)
)

-- The in-app inbox
Notifications (
  Id            uniqueidentifier PK,
  RecipientId   uniqueidentifier FK -> Users,
  EventId       uniqueidentifier NOT NULL,      -- OutboxMessages.Id: makes delivery idempotent
  Type          tinyint  NOT NULL,              -- CommentOnWatchedTask, Mention
  TaskId        uniqueidentifier NOT NULL,
  CommentId     uniqueidentifier NULL,
  ActorId       uniqueidentifier NOT NULL,
  CreatedAtUtc  datetime2 NOT NULL,
  ReadAtUtc     datetime2 NULL
)
UNIQUE INDEX UX_Notifications_Recipient_Event (RecipientId, EventId)
INDEX IX_Notifications_Inbox (RecipientId, CreatedAtUtc DESC, Id) INCLUDE (ReadAtUtc)

NotificationPreferences (
  UserId   uniqueidentifier FK -> Users,
  Type     tinyint NOT NULL,
  Channel  tinyint NOT NULL,                    -- InApp, Email
  Enabled  bit     NOT NULL,
  PRIMARY KEY (UserId, Type, Channel)
)
```

There are no foreign keys from `Notifications` to tasks or comments on purpose. The inbox should survive a task deletion (it shows "task was deleted"), and a cascade would make deleting a task slow for busy tasks.

## API

Same conventions as the comments API: JWT required, keyset paging with an opaque `before` cursor, 404 for things the user cannot see.

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/notifications?before={cursor}&unreadOnly=true` | Inbox, newest first |
| GET | `/api/notifications/unread-count` | Badge count (cheap: uses the inbox index) |
| POST | `/api/notifications/{id}/read` | Mark one as read (idempotent) |
| POST | `/api/notifications/read-all` | Mark all as read, up to the newest one the client has seen |
| PUT / DELETE | `/api/tasks/{taskId}/watch` | Follow / unfollow a task |
| GET / PUT | `/api/me/notification-preferences` | Channels per notification type |
| POST/PUT comment | body gains `mentionedUserIds: Guid[]` | The UI picks people from a list; the server checks they can see the task |

Mentions come as **explicit ids** from the client's people picker, not by parsing `@name` out of the text. Names are not unique, and parsing makes the server guess. On edit, only mentions that were not there before trigger notifications.

## Alternatives considered

| Option | Pros | Cons | When |
|---|---|---|---|
| **In-process, after `SaveChanges`** (MediatR `INotification`) | Simplest, no new tables | Lost on crash or deploy; slows the request; email failures surface to the commenter | Prototype only |
| **Outbox + BackgroundService** (proposed) | Reliable, no new infrastructure, testable | Polling delay (seconds); we write the dispatcher ourselves; the DB does the queue work | First version |
| **Outbox + message broker** (Azure Service Bus / RabbitMQ) | Many independent consumers (email, push, analytics), retries and dead-letter built in, scales out | New infrastructure to run and monitor | Several consumers, or other services need the events |
| **Kafka / Event Hubs** | Replayable event log, very high volume | Heavy for this product; ordering and partitioning to design | Event-driven platform across many services |
| **Redis Pub/Sub** | Already deployed | Fire-and-forget: a message is lost if no subscriber is connected | Never as the source of truth; fine for a real-time fan-out hint |
| **Redis Streams** | Consumer groups, acknowledgements, already deployed | Our Redis is configured as a cache (eviction, persistence); we would be mixing roles | Only with a separately configured Redis |
| **SQL Server CDC → Debezium** | No app changes to capture events | Captures row changes, not intent ("mention" isn't a row change); operations heavy | Integrating legacy tables |
| **Hosted service** (SendGrid, Novu, Knock) for fan-out and templates | Email templates, digests, preferences UI out of the box | Cost, vendor lock-in, data leaves our system | When notification features grow (digests, mobile push) |

Storage: the inbox (`Notifications`) is a good fit for a document or NoSQL store partitioned by `RecipientId`, for example Cosmos DB or DynamoDB. The only query is "my notifications, newest first". At this product's scale, SQL Server with the index above is enough, and it keeps one database to back up and secure.

## Email

- A separate queue or table of outgoing emails, sent by its own worker with retries, so a provider outage never affects the API.
- A digest window, for example one email per task per 10 minutes, to avoid one email per comment in a busy discussion.
- Unsubscribe link → `NotificationPreferences`.

## Monitoring

- Outbox lag: the age of the oldest unprocessed row. Alert if it exceeds 1 minute.
- Failed messages (`Attempts >= N`), email send failures, and notifications created per minute.
- Log the outbox message id on both sides, so one comment can be traced to every notification it caused.

## Rough effort

- Outbox + dispatcher + watchers + in-app inbox (API + bell UI): about 3–4 days with tests.
- Mentions picker: 1–2 days.
- Email with digest: 2–3 days, depending on the provider.
