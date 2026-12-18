# Next step: Rate limiting

Status: **proposal, not built**. The comment endpoints validate input (length, empty text) and are idempotent per `Idempotency-Key`, but nothing limits **how often** a user can call them.

## Why it matters

- **Abuse and accidents:** a script, or a buggy client in a retry loop, can flood a task with comments or hammer the list endpoint.
- **Cost protection:** every comment write is a DB transaction, and with notifications (see `NOTIFICATIONS.md`) it also causes emails. Spam turns into email spam.
- **The existing API has the same gap.** `POST /api/Auth/login` has no limit, so passwords can be brute-forced. That is the most important limit to add, and it belongs to the production-readiness review (Section 2), but the same mechanism covers both.

## Proposed design (ASP.NET Core built-in rate limiter)

.NET 8 ships `Microsoft.AspNetCore.RateLimiting`, so no extra package is needed.

```csharp
// Same lookup as CurrentUserService: the JWT handler maps "sub" to NameIdentifier by default,
// so reading only "sub" would put every user into one shared bucket.
static string UserKey(HttpContext http) =>
    http.User.FindFirstValue(JwtRegisteredClaimNames.Sub)
    ?? http.User.FindFirstValue(ClaimTypes.NameIdentifier)
    ?? "anonymous";

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = (context, _) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
            context.HttpContext.Response.Headers.RetryAfter = ((int)retryAfter.TotalSeconds).ToString();
        return ValueTask.CompletedTask;
    };

    // Writes: short bursts are fine (a quick back-and-forth), sustained spam is not.
    options.AddPolicy("comment-writes", http =>
        RateLimitPartition.GetTokenBucketLimiter(
            partitionKey: UserKey(http),
            _ => new TokenBucketRateLimiterOptions
            {
                TokenLimit = 10,                          // burst
                TokensPerPeriod = 1,
                ReplenishmentPeriod = TimeSpan.FromSeconds(6),   // ~10 per minute sustained
                QueueLimit = 0,
                AutoReplenishment = true
            }));

    // Reads: generous; protects against tight polling loops.
    options.AddPolicy("comment-reads", http =>
        RateLimitPartition.GetSlidingWindowLimiter(
            UserKey(http),
            _ => new SlidingWindowRateLimiterOptions
            {
                PermitLimit = 120, Window = TimeSpan.FromMinutes(1), SegmentsPerWindow = 6, QueueLimit = 0
            }));

    // Login: per client IP (no user yet). Account lockout per email is a separate, complementary control.
    options.AddPolicy("login", http =>
        RateLimitPartition.GetFixedWindowLimiter(
            http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1), QueueLimit = 0 }));
});

app.UseAuthentication();
app.UseRateLimiter();      // after authentication, so the user id is known
app.UseAuthorization();
```

- **Endpoints:** `[EnableRateLimiting("comment-writes")]` on POST, PUT and DELETE of `TaskCommentsController`; `"comment-reads"` on GET; `"login"` on `AuthController.Login`.
- **Partitioned by user id** (the same claim `CurrentUserService` reads), not by IP. Teammates behind one office NAT share an IP, but each has their own limit.
- **Configurable** like `Comments:*`: a `RateLimiting` section bound to options with `ValidateOnStart`, so limits can be tuned per environment without a redeploy of code.
- **Admins** are not exempt by default. A compromised admin token is the worst case.
- **Behind a proxy:** for IP-based policies, configure `ForwardedHeadersOptions` with the known proxy addresses. Otherwise every request looks like it comes from the proxy, or a client can spoof `X-Forwarded-For`.

### Idempotent retries

A retry with the same `Idempotency-Key` counts against the limit, because the limiter runs before the handler. This is acceptable: legitimate retries are rare and the bucket allows bursts. Exempting replays would need a lookup before the limiter, which is more cost than benefit.

### Client

`src/lib/api.ts` already passes the HTTP status through (`ErrorResponse.status`). On 429, the comment box keeps the text (as it does for any failure, through the rollback) and shows "You're commenting too fast. Try again in N seconds", using `Retry-After`. The web app would need a small change to read that header.

## Limitation: one limiter per instance

The built-in limiter keeps its counters **in memory, per API instance**. With 3 instances behind a load balancer, a user effectively gets 3× the limit. Options when that matters:

| Option | How | Pros | Cons |
|---|---|---|---|
| **Built-in, per instance** (proposed first) | `AddRateLimiter` | No dependencies, no latency, well tested | Limit × instance count; resets on deploy |
| **Distributed counter in Redis** | Fixed window with `INCR` + `EXPIRE`, or sliding window with a sorted set; a Lua script makes check-and-increment atomic; plugged in as a custom `PartitionedRateLimiter` | Exact global limits, reuses our Redis | A Redis round trip per request; Redis outage must fail open (allow) |
| **At the edge** (nginx `limit_req`, Azure API Management, Front Door / WAF, Cloudflare) | Configured in front of the API | Stops floods before they reach the app; protects all endpoints and the login | Usually IP-based (it doesn't see the user id unless the JWT is validated at the gateway); separate config to manage |
| **Combination** (recommended at scale) | Coarse IP limits at the edge + per-user limits in the app | Defence in depth | Two places to tune |

Additional controls that are not rate limits but solve neighbouring problems:
- **Login:** lock the account for some minutes after N failures per email; add a CAPTCHA after repeated failures.
- **Content:** a maximum number of comments per task per user per day, and spam heuristics such as repeated identical text. Product decisions, not needed now.

## Data and API

- No new tables. Optionally log rejections (user, policy, endpoint) as structured logs and metrics, not in the database.
- No new endpoints. Existing endpoints can return `429 Too Many Requests` with `Retry-After`. Document it in the Swagger annotations and the README error table.

## Testing

- Unit test: the partition key comes from the user id claim, both as `sub` and as the mapped `NameIdentifier`.
- Functional test: set a tiny limit in test configuration (for example 2 writes), call 3 times, and expect 201, 201, 429 with a `Retry-After` header. Another user is not affected.

## Monitoring

- Count of 429 responses per policy and per user. A spike means abuse, or limits set too tight for real use.
- Alert when one user hits the write limit repeatedly, which may be a compromised token.

## Rough effort

- Built-in limiter with configurable policies on comments and login, a client message, and tests: about 1 day.
- Redis-backed distributed limiter: 1–2 more days.
