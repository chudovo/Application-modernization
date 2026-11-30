# Case 14: Session state from process memory to Redis

A shop that runs on one server and remembers things between requests in the memory of its own process, and the same
shop keeping that state in Redis so that it can run in any number of copies behind a load balancer.

Eight scenarios drive the shop over HTTP with a browser that keeps cookies. The test load balancer has no sticky
sessions: every request of a browser goes to the next instance.

| | Before | After |
|---|---|---|
| Instances | one | any number |
| Session (cart, checkout steps) | in-memory session store | Redis, same session API |
| Keys that encrypt cookies | created by each instance for itself | shared through Redis |
| Cached price list | `IMemoryCache` | Redis, dropped for everyone on a change |
| Failed login counter | a dictionary in the process | `INCR` in Redis with an expiry |
| Order numbers | a counter in the process | `INCR` in Redis |
| When the store is away | cannot happen | 503 with a message, instance reports not ready |

## Layout

```
scenarios/                the eight scenarios and the test load balancer, shared by both test projects
before/src/Shop.Web/      the shop with its state in process memory
before/tests/             the scenarios on one server; and, for the record, on two servers unchanged
after/src/Shop.Web/       the shop with its state in Redis
after/tests/              the scenarios on one, two and five servers; five tests of instances coming and going
```

## Run it

You need the .NET 10 SDK and, for the new version, a Redis server. With Docker:

```bash
docker run -d -p 63790:6379 redis:7
```

```bash
dotnet test before/tests/Shop.Tests --filter "Kind!=Attempt"
```

```bash
dotnet test after/tests/Shop.Tests
```

Another Redis: set `SHOP_REDIS`. Every test uses its own key prefix.

## What is verified, and what is not

| Check | Where | Result |
|---|---|---|
| 8 scenarios, old shop, one server | CI | 8 / 8 |
| 8 scenarios, new shop, one server | CI, Redis 7 | 8 / 8 |
| 8 scenarios, new shop, two servers | CI, Redis 7 | 8 / 8 |
| 8 scenarios, new shop, five servers | CI, Redis 7 | 8 / 8 |
| 5 tests: instances replaced, added, Redis away, cookies, counters | CI, Redis 7 | 5 / 5 |

Not verified:

- **A real load balancer and real machines.** The instances are started in one test process on local ports, each
  with its own services, and the "load balancer" is a handler that rotates requests. No network between them.
- **Redis itself failing over.** One Redis, either reachable or not. Replication, persistence settings, eviction
  under memory pressure and what a failover does to sessions are not covered.
- **Load.** No measurement of what a round trip to Redis per request costs.
- **Session size.** The cart here is a few bytes. Applications that put large object graphs into the session have a
  different problem, and usually a serialisation problem first.

## What happens when the old shop is simply started twice

This is measured by the same scenarios ([`before/tests`](before/tests/Shop.Tests/Topologies.cs), marked
`Kind=Attempt` so that they do not fail the build):

| | Scenarios passing |
|---|---|
| Old shop, one server | 8 of 8 |
| Old shop, two servers | 1 of 8 |
| Old shop, two servers, cookie encryption keys on a shared folder | 3 of 8 |
| New shop, one, two or five servers | 8 of 8 |

**The first thing that breaks is signing in.** ASP.NET Core encrypts the authentication cookie with keys that each
instance creates for itself and keeps on its own disk. The second instance cannot read a cookie issued by the first
and answers 401. Nothing about sessions is involved yet. The one scenario that passes is the one that expects to be
signed out.

**With shared keys, signing in works and five scenarios still fail**, each for a piece of state that lives in one
process:

| Scenario | On two servers |
|---|---|
| Items added one after another are all in the cart | each instance has its own cart; the customer sees one or the other |
| Checkout in two steps | the address was given to one instance, the confirmation goes to the other |
| A changed price is the price everywhere | the instance that did not get the change keeps serving its cached list |
| Three wrong passwords lock the account | each instance counts for itself, so the limit is three per instance |
| Twenty orders get twenty different numbers | both instances count from 1001 |

The last three have nothing to do with sessions, and a migration that only moves the session store leaves them in
place. They do not show as errors: a stale price and a duplicate order number look like data.

## What changed

All in [`after/src/Shop.Web/Program.cs`](after/src/Shop.Web/Program.cs).

```csharp
// Sessions: the same session API as before, stored in Redis instead of in this process.
builder.Services.AddStackExchangeRedisCache(o => { /* connection, key prefix */ });
builder.Services.AddSession(o => o.Cookie.Name = "shop.session");

// A cookie issued by one copy must be readable by every other, so the keys are shared too.
builder.Services.AddDataProtection().SetApplicationName("shop").PersistKeysToStackExchangeRedis(redis, prefix + "data-protection-keys");
```

The endpoints that use the session did not change. The price list moved from `IMemoryCache` to `IDistributedCache`,
and the two counters became `INCR` on a Redis key, which is atomic.

## The store can now be away

Before, the session could not fail. Now it is a network call, and the default behaviour is the dangerous one: the
session middleware treats a store it cannot reach as an **empty session**. The customer is not shown an error. They
are shown an empty cart. (Checked separately with a store that fails on every call: the application answers 200,
reports the item as added, and returns an empty cart.)

```csharp
app.UseSession();
// Loading it explicitly turns that into an error, which is answered with 503.
app.Use(async (context, next) =>
{
    await context.Session.LoadAsync();
    await next();
});
```

Two more things surfaced when the test for this first ran and returned 500 instead of 503:

- The Redis error arrives wrapped, for example by the code that loads the cookie encryption keys, so the handler has
  to look at inner exceptions.
- The liveness check must answer before anything that needs Redis is touched, or a Redis outage makes the platform
  restart every instance, which helps nobody. Readiness is the check that fails.

## Instances coming and going

[`CloudTests.cs`](after/tests/Shop.Tests/CloudTests.cs):

- Every instance is replaced, as in a deployment, and a signed-in customer keeps the session and the cart.
- An instance added later serves existing sessions at once.
- The cookies carry no cart data; Redis holds the session and the key ring under the application's prefix.
- Without Redis the instance is live, not ready, and answers requests with 503 and a message.
- Three wrong passwords sent to three different instances add up to three, and the counter expires by itself.
