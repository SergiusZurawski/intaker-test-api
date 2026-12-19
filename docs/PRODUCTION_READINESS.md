# Production readiness review

What has to happen before this API can run in production, in priority order. Items marked ✔ were reproduced on a running copy of the API; the rest come from reading the code.

**Implemented in this branch:** team-scoped authorization (item 3).

## P0: fix before any real user data

| # | Problem | What to do |
|---|---|---|
| 1 | ✔ **The JWT signing key is in the repository** (`appsettings.json`). Anyone who has read it can create a valid Admin token. | Generate a new key per environment, load it from a secret store (Key Vault, or environment variables at least), and refuse to start without one. Treat the current key as leaked. Same for the SQL `sa` password in `docker-compose.yml`; the app should also use its own login with limited rights, not `sa`. |
| 2 | ✔ **A known Admin account is created in every environment.** The seed data is part of a migration, so `admin@example.com` / `pass1234` would exist in production, along with the demo users. | Move demo data out of the migrations into a development-only seeder. Create the first Admin with a one-time setup step. |
| 3 | ✔ **Any logged-in user could read, change and delete other teams' data** by ID (IDOR), on 8 endpoints. | **Done in this branch**, see below. |
| 4 | ✔ **Unlimited login attempts.** 30 wrong passwords in a row were all processed. | Rate limit login per IP and per account (`429` with `Retry-After`), and alert on spikes. |

## P1: fix before relying on it

| # | Problem | What to do |
|---|---|---|
| 5 | ✔ **Redis is a single point of failure.** With Redis down, the sprint list returns 500. Creating a task also returns 500 **although the task was saved**, so a user who retries creates duplicates. | The cache is an optimization: on a Redis error, log it, count it, and continue with the database. Use short timeouts so a slow Redis doesn't slow every request. |
| 6 | ✔ **The API exits if SQL Server isn't ready**, because migrations run once at startup. With several instances, they would all try to migrate at once, and the app needs rights to change the schema. | Run migrations as a separate deployment step. Add `EnableRetryOnFailure` for short database outages. Keep migrations backwards compatible (add first, remove in a later release). |
| 7 | ✔ **No health checks.** | `/health/live` (process is up) and `/health/ready` (SQL Server reachable). Redis should report "degraded", not "down", once item 5 is done. |
| 8 | **Hard to troubleshoot:** plain console logs, no correlation ID, metrics or traces. | Structured logs, OpenTelemetry for requests, SQL and Redis, a correlation ID in every error response, and alerts on error rate and latency. |
| 9 | **Real bugs can look like conflicts.** Every `InvalidOperationException` becomes a 409 with its internal message, including ones thrown by EF Core or .NET. | Use specific exception types for expected cases; everything else is a 500 with a generic message. |
| 10 | ✔ **A wrong password returns 403**, but the API documentation says 401. | Return 401. |
| 11 | **Silent overwrites.** Two people editing the same task or sprint: the last save wins. | `rowversion` and a 409, as task comments do in the other PR. |
| 12 | **Tokens last 24 hours and can't be revoked.** An Admin who is demoted stays an Admin until the token expires. | Short-lived access tokens plus refresh tokens that can be revoked. |

## P2: next

- ✔ **CORS allows every origin.** Restrict it to the web app's address per environment.
- **No paging** on sprints, teams, users and the board. The sprint list also loads every task just to count them.
- **Registration race:** two requests with the same email at the same time give one of them a 500 instead of a 409.
- **No CI:** build, test, and scan for vulnerable packages and secrets on every pull request. (`dotnet list package --vulnerable` currently reports none.)
- **The README** shows a `role` field when registering. The API ignores it and always creates a Member, which is the right behaviour; the example should be corrected.

---

# The improvement: team-scoped authorization

## The problem
The API checked *who you are*, but for most endpoints not *whether the item is yours*. With the ID of a task, sprint or team, a user from any team, or from no team, could:

| Endpoint | Effect |
|---|---|
| `GET /api/tasks/{id}` · `GET /api/sprints/{id}/board` | Read another team's work |
| `GET /api/teams/{id}/members` | Read names and emails of another team |
| `POST /api/tasks` · `PUT /api/tasks/{id}` · `PATCH /api/tasks/{id}/status` · `PUT /api/sprints/{id}` | Add to or change another team's work |
| `DELETE /api/tasks/{id}` | Delete it |

IDs are random, so they are hard to guess, but they appear in URLs, logs and screenshots. Being hard to guess is not access control.

## Why this one
- It breaks a promise the README makes: "Member: own team's resources only".
- It's a fault in the application's own logic. No firewall, gateway or configuration can fix it.
- It's small, and tests can prove it: 27 of the 43 tests written first failed on the original code.

Items 1 and 2 are at least as serious, and **this fix doesn't protect against a forged Admin token.** They are mostly configuration and deployment work that depends on the hosting environment, so they are described here rather than half-done. They should be the next step.

## What changed
`TeamAccessGuard` (Application layer) is the single place that decides. Handlers call it instead of loading the item directly.

- **Admins** can access everything. **Members** can access only their own team's items.
- **Anyone else gets 404, not 403**, with the same message as for an ID that doesn't exist. A 403 would confirm that the ID is real.
- **Team members are checked before the cache**, so cached data is protected too.
- **The user's team comes from the database, not the token**, so moving someone to another team takes effect on their next request. The cost is one lookup by primary key.
- **Assignee:** a task can be assigned only to a member of the sprint's team or an Admin (400 otherwise). Before, any user ID was accepted, and an unknown one caused a 500. An assignee who has since left the team doesn't block other edits.

## Alternatives considered
- **A MediatR pipeline behaviour** with a marker interface on each request: new requests are covered more automatically, but the rule is less visible, and the item is loaded twice. Worth it if the number of endpoints grows.
- **EF Core global query filters** by team: hard to forget, but hidden, and Admin access needs exceptions to the filter.
- **ASP.NET Core resource-based authorization:** the standard tool, but it returns 403 by default and would move the rule out of the Application layer, where the rest of the business rules are.

**The main weakness of this approach:** a developer can forget to call the guard in a new handler. The tests list every endpoint that takes an ID, so a new endpoint needs to be added there.

## How to test
```bash
docker compose -p intaker-test-api up -d tasktrackingsystem.sqlserver
dotnet test TaskTrackingSystem.AuthorizationTests
```
The tests run the real API in memory against SQL Server, in their own database (`TaskTrackingDb_AuthorizationTests`), which is recreated on every run. To use another server, set `AUTHORIZATION_TESTS_CONNECTION_STRING`.

By hand, in Swagger (all passwords `pass1234`):
1. Log in as `olivia.reyes@mailhub.net` (Main team) and open `GET /api/tasks/d0000001-0000-0000-0000-000000000001`: 200.
2. Log in as `grace.lindqvist@nordic.dev` (Platform Engineering) and open the same task: 404.
