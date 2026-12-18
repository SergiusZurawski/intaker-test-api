# Next step: Real-time comment updates (SignalR)

Status: **proposal, not built**. In the MVP, the open thread updates for the user's own actions (optimistic add, edit, delete). Comments from others appear when the task is reopened, when "Load earlier comments" is used, or when a 409 conflict triggers a reload.

## Goal

- An open task dialog shows comments added, edited or deleted by teammates within about a second.
- Board cards update their comment count without a page refresh.
- Real-time is an **improvement on top of** the REST API, never the only way to get data. If the socket drops, the UI still works and catches up by re-fetching.

## Design

### Hub and groups

```
/hubs/tasks   (one hub, JWT-authenticated)

Client → server
  JoinTask(taskId)      // when the task dialog opens
  LeaveTask(taskId)     // when it closes
  JoinSprint(sprintId)  // when a board is shown (for counts)
  LeaveSprint(sprintId)

Server → client
  CommentAdded(comment)          // viewer-neutral payload, see below
  CommentEdited(comment)
  CommentDeleted(taskId, commentId)
  CommentCountChanged(taskId, count)   // sent to the sprint group
```

- **Groups:** `task:{taskId}` and `sprint:{sprintId}`. Publishing only to the right group avoids broadcasting to everyone.
- **Join checks:** `JoinTask` runs the same `ITaskAccessGuard` as the REST endpoints. A user from another team gets a `HubException`, so they cannot listen to a task they cannot read. `JoinSprint` checks the sprint's team the same way.
- **Viewer-neutral payload:** the REST `CommentDto` holds per-viewer fields (`canEdit`, `canDelete`). A group message goes to many viewers, so it carries the facts (`authorId`, `isDeleted`, `rowVersion`), and the client works out the flags: `canEdit = authorId === me && !isDeleted`; delete also allows Admin. The server still enforces the rules on every write; the flags only decide which buttons to show.

### Where the events come from

Two options:
1. **Directly after `SaveChanges`** in the command handlers, through `IHubContext<TaskHub>`. Simple, but best effort: a crash right after the commit loses the event. Acceptable, because clients re-fetch on reconnect and the next open.
2. **From the outbox** described in `NOTIFICATIONS.md`. The dispatcher publishes to SignalR after the transaction. It is reliable and keeps the handlers free of real-time code.

Proposal: start with (1) behind a small `ICommentEvents` interface in Application, and move to (2) once the outbox exists. The handlers don't change.

### Authentication

- Browsers cannot set an `Authorization` header on a WebSocket. The SignalR client sends the JWT as the `access_token` query string, and the API reads it in `JwtBearerEvents.OnMessageReceived`, only for paths under `/hubs`.
- Access tokens in query strings can end up in proxy logs. Mitigations: keep the token short-lived, or exchange it for a short-lived hub ticket, and never log query strings for `/hubs`.
- **CORS:** the JS client sends credentials by default, which does not work with the current `AllowAnyOrigin()` policy. Either list the web origins explicitly with `AllowCredentials()`, or set `withCredentials: false` on the client (we use bearer tokens, not cookies).
- **Revocation:** a connection outlives the moment someone leaves a team. Group membership is checked when joining; when team membership changes, the server should remove that user's connections from the team's groups, or force a reconnect. Connections should also close when the token expires.

### Client behaviour

- Use `withAutomaticReconnect()`. On `onreconnected`, re-join the groups and **re-fetch the newest page**: events sent while disconnected are not replayed.
- **De-duplicate by comment id:** the author receives their own `CommentAdded` while the optimistic item is being replaced. Comments already in the list are ignored.
- **Order and stale events:** apply an edit only if its `rowVersion` is newer than the one shown; drop older ones. If an event refers to a comment the client doesn't have (for example on an older, unloaded page), ignore it.
- The open edit box is never overwritten by an incoming edit. The user keeps their text, and saving gives the normal 409 conflict.

### Scaling out

- With more than one API instance, a message published on instance A must reach clients connected to instance B. Options:
  - **Redis backplane** (`Microsoft.AspNetCore.SignalR.StackExchangeRedis`). We already run Redis. It uses Redis Pub/Sub, which is fine here because the REST API stays the source of truth. Use a separate Redis database, or at least a channel prefix.
  - **Azure SignalR Service:** offloads all connections from the API servers and needs no sticky sessions. Best when there are many connections or the API runs on Azure.
- Without Azure SignalR, the load balancer needs **sticky sessions**, unless every client uses WebSockets with `skipNegotiation`.
- The web app is served by nginx. If the hub is reached through it, the proxy needs the WebSocket upgrade headers (`Upgrade`, `Connection`) and a longer read timeout.

## Data and API changes

- No new tables.
- New endpoint: the hub at `/hubs/tasks`.
- REST additions:
  - `GET /api/tasks/{taskId}/comments?after={cursor}` would let a reconnecting client fetch only what it missed. Optional: re-fetching the newest page is usually enough.
  - The board's count could come from `CommentCountChanged` instead of refetching the whole board.

## Alternatives considered

| Option | Pros | Cons | When |
|---|---|---|---|
| **Polling** the open thread (for example every 10–15 s, only while the dialog is open) | Trivial, works through any proxy, no new infrastructure | Delay; load grows with open dialogs; needs an `after` cursor to be efficient | Good first step if "live" is nice-to-have |
| **Long polling** | No WebSockets needed | Server holds requests; more complex than polling for little gain | SignalR falls back to it anyway |
| **Server-Sent Events** | One-way server → client over plain HTTP, simple, auto-reconnect in browsers | One direction only; we would build groups and fan-out ourselves; limited connections per domain on HTTP/1.1 | One-way feeds where SignalR is not available |
| **SignalR** (proposed) | First-class in .NET, groups, reconnect, transport fallback, Redis or Azure scale-out | Sticky sessions or Azure SignalR; one more thing to secure | .NET stack, two-way potential (typing indicators, presence) |
| **Raw WebSockets** | Full control | Reinvents groups, reconnect, fallback and scale-out | Special protocols only |
| **Managed pub/sub** (Azure Web PubSub, Ably, Pusher) | No connection handling in our servers, global scale | Cost, vendor, data leaves our system | Large audiences or a non-.NET backend |

## Risks

- **Silent desync:** a client believes it is up to date while it missed events. Mitigation: re-fetch on reconnect and when the dialog opens; REST remains the source of truth.
- **Load:** every open board holds a connection. Watch concurrent connections and memory per instance; Azure SignalR removes this from the API servers.
- **Security:** a missing access check on `JoinTask` would leak other teams' comments. Cover it with a functional test, as the REST access rules are covered today.

## Rough effort

- Hub, auth, groups, events from handlers, client hook with reconnect and de-duplication: about 2–3 days with tests.
- Redis backplane: half a day.
- Moving events to the outbox: about 1 day, once the outbox exists.
