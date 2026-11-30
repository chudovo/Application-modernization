using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StackExchange.Redis;

ShopApp.Build(args).Run();

/// <summary>
/// The same shop, able to run in any number of copies. What it has to remember between two requests is in Redis,
/// where every copy finds it: sessions, the keys that encrypt cookies, the cached price list, failed logins,
/// the order number.
/// </summary>
public static class ShopApp
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configure?.Invoke(builder);

        // One connection to Redis for everything. It does not fail the start-up if Redis is away; requests do.
        var prefix = builder.Configuration["Redis:Prefix"] ?? "shop:";
        var redisOptions = ConfigurationOptions.Parse(builder.Configuration["Redis:Connection"] ?? "localhost:6379");
        redisOptions.AbortOnConnectFail = false;
        redisOptions.ConnectTimeout = redisOptions.SyncTimeout = redisOptions.AsyncTimeout = 1500;
        var redis = ConnectionMultiplexer.Connect(redisOptions);
        builder.Services.AddSingleton<IConnectionMultiplexer>(redis);
        builder.Services.AddSingleton(new RedisKeys(prefix));

        // Sessions: the same session API as before, stored in Redis instead of in this process.
        builder.Services.AddStackExchangeRedisCache(o =>
        {
            o.ConnectionMultiplexerFactory = () => Task.FromResult<IConnectionMultiplexer>(redis);
            o.InstanceName = prefix + "cache:";
        });
        builder.Services.AddSession(o => o.Cookie.Name = "shop.session");

        // Cookies are encrypted with keys that each instance would otherwise create for itself. A cookie issued by one
        // copy must be readable by every other, so the keys are shared too.
        builder.Services.AddDataProtection().SetApplicationName("shop").PersistKeysToStackExchangeRedis(redis, prefix + "data-protection-keys");

        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "shop.auth";
            o.Events.OnRedirectToLogin = context => { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<PriceList>();
        builder.Services.AddSingleton<LoginGuard>();
        builder.Services.AddSingleton<OrderNumbers>();
        builder.Services.TryAddSingleton<PriceDatabase>();

        var app = builder.Build();

        // Health checks answer before anything that needs Redis is touched.
        // Liveness: the process answers. Readiness: it can reach Redis, without which it can do nothing useful.
        app.Use(async (context, next) =>
        {
            if (context.Request.Path == "/healthz/live")
            {
                await context.Response.WriteAsJsonAsync(new { status = "live" });
            }
            else if (context.Request.Path == "/healthz/ready")
            {
                var reachable = true;
                try { await redis.GetDatabase().PingAsync(); }
                catch (Exception e) when (IsRedisDown(e)) { reachable = false; }
                context.Response.StatusCode = reachable ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(new { status = reachable ? "ready" : "redis is unreachable" });
            }
            else
            {
                await next();
            }
        });

        // Redis being away is not a bug in the request. Say so, with a status a load balancer understands.
        app.Use(async (context, next) =>
        {
            try { await next(); }
            catch (Exception e) when (IsRedisDown(e) && !context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(new { error = "The shop cannot reach its session store right now." });
            }
        });

        app.UseSession();
        // The session middleware treats a store it cannot reach as an empty session: the customer would simply see an
        // empty cart. Loading it explicitly turns that into an error, which the block above answers with 503.
        app.Use(async (context, next) =>
        {
            await context.Session.LoadAsync();
            await next();
        });
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapPost("/login", async (Credentials credentials, LoginGuard guard, HttpContext http) =>
        {
            if (await guard.IsLockedAsync(credentials.User)) return Results.Json(new { error = "Too many failed attempts. Try again later." }, statusCode: StatusCodes.Status429TooManyRequests);
            if (credentials.Password != "secret-" + credentials.User)
            {
                await guard.FailedAsync(credentials.User);
                return Results.Json(new { error = "Wrong user name or password." }, statusCode: StatusCodes.Status401Unauthorized);
            }
            await guard.SucceededAsync(credentials.User);
            var identity = new ClaimsIdentity([new Claim(ClaimTypes.Name, credentials.User)], CookieAuthenticationDefaults.AuthenticationScheme);
            await http.SignInAsync(new ClaimsPrincipal(identity));
            return Results.Ok(new { user = credentials.User });
        });

        app.MapPost("/logout", async (HttpContext http) =>
        {
            http.Session.Clear();
            await http.SignOutAsync();
            return Results.Ok();
        });

        app.MapGet("/me", (HttpContext http) => new { user = http.User.Identity!.Name }).RequireAuthorization();

        app.MapGet("/prices", async (PriceList prices) => await prices.AllAsync());

        app.MapPut("/admin/prices/{sku}", async (string sku, PriceChange change, PriceList prices) =>
        {
            await prices.SetAsync(sku, change.Price);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapPost("/cart/items", (CartItem item, HttpContext http) =>
        {
            var cart = Cart.Load(http.Session);
            cart.Add(item);
            cart.Save(http.Session);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapGet("/cart", async (HttpContext http, PriceList prices) => Cart.Load(http.Session).View(await prices.AllAsync())).RequireAuthorization();

        // Checkout in two steps: the address is kept between them.
        app.MapPost("/checkout/address", (Address address, HttpContext http) =>
        {
            http.Session.SetString("address", JsonSerializer.Serialize(address));
            return Results.Ok();
        }).RequireAuthorization();

        app.MapPost("/checkout/confirm", async (HttpContext http, PriceList prices, OrderNumbers numbers) =>
        {
            var cart = Cart.Load(http.Session);
            var address = http.Session.GetString("address");
            if (cart.Items.Count == 0) return Results.BadRequest(new { error = "The cart is empty." });
            if (address is null) return Results.BadRequest(new { error = "The delivery address is missing." });

            var order = new { number = await numbers.NextAsync(), user = http.User.Identity!.Name, address = JsonSerializer.Deserialize<Address>(address), cart = cart.View(await prices.AllAsync()) };
            http.Session.Remove("cart");
            http.Session.Remove("address");
            return Results.Ok(order);
        }).RequireAuthorization();

        return app;
    }

    // The Redis error is often wrapped, for example by the code that loads the cookie encryption keys.
    private static bool IsRedisDown(Exception? e)
    {
        for (; e is not null; e = e.InnerException)
            if (e is RedisException or RedisTimeoutException) return true;
        return false;
    }
}

public record Credentials(string User, string Password);
public record PriceChange(decimal Price);
public record CartItem(string Sku, int Quantity);
public record Address(string Street, string City);

public class Cart
{
    public List<CartItem> Items { get; set; } = [];

    public static Cart Load(ISession session) =>
        session.GetString("cart") is { } json ? JsonSerializer.Deserialize<Cart>(json)! : new Cart();

    public void Save(ISession session) => session.SetString("cart", JsonSerializer.Serialize(this));

    public void Add(CartItem item)
    {
        var existing = Items.FirstOrDefault(i => i.Sku == item.Sku);
        Items.Remove(existing!);
        Items.Add(new CartItem(item.Sku, (existing?.Quantity ?? 0) + item.Quantity));
    }

    public object View(IReadOnlyDictionary<string, decimal> prices) => new
    {
        items = Items.OrderBy(i => i.Sku).Select(i => new { sku = i.Sku, quantity = i.Quantity, price = prices[i.Sku] }),
        total = Items.Sum(i => i.Quantity * prices[i.Sku]),
    };
}

/// <summary>Stands in for the database with the prices. Every instance of the shop talks to the same one.</summary>
public class PriceDatabase
{
    private readonly ConcurrentDictionary<string, decimal> _prices = new(new Dictionary<string, decimal> { ["CHAIR"] = 89.50m, ["DESK"] = 349.00m, ["LAMP"] = 39.99m });
    public SortedDictionary<string, decimal> Read() => new(_prices);
    public void Write(string sku, decimal price) => _prices[sku] = price;
}

public record RedisKeys(string Prefix)
{
    public RedisKey For(string name) => Prefix + name;
}

/// <summary>
/// Reading prices is slow, so the list is cached, in Redis: a price change on one instance drops the list for all.
/// </summary>
public class PriceList(PriceDatabase database, IDistributedCache cache)
{
    public async Task<IReadOnlyDictionary<string, decimal>> AllAsync()
    {
        if (await cache.GetStringAsync("prices") is { } cached) return JsonSerializer.Deserialize<SortedDictionary<string, decimal>>(cached)!;

        var prices = database.Read();
        await cache.SetStringAsync("prices", JsonSerializer.Serialize(prices), new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10) });
        return prices;
    }

    public async Task SetAsync(string sku, decimal price)
    {
        database.Write(sku, price);
        await cache.RemoveAsync("prices");
    }
}

/// <summary>Three wrong passwords lock a user out for a minute. The count is kept where every instance adds to it.</summary>
public class LoginGuard(IConnectionMultiplexer redis, RedisKeys keys)
{
    private RedisKey Key(string user) => keys.For("login-failures:" + user);

    public async Task<bool> IsLockedAsync(string user) => (long)await redis.GetDatabase().StringGetAsync(Key(user)) >= 3;

    public async Task FailedAsync(string user)
    {
        var db = redis.GetDatabase();
        await db.StringIncrementAsync(Key(user));
        await db.KeyExpireAsync(Key(user), TimeSpan.FromMinutes(1));
    }

    public Task SucceededAsync(string user) => redis.GetDatabase().KeyDeleteAsync(Key(user));
}

/// <summary>Order numbers count up from 1000. INCR is atomic in Redis, so two instances never get the same number.</summary>
public class OrderNumbers(IConnectionMultiplexer redis, RedisKeys keys)
{
    public async Task<long> NextAsync() => 1000 + await redis.GetDatabase().StringIncrementAsync(keys.For("order-number"));
}
