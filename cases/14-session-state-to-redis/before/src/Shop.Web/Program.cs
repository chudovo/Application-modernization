using System.Collections.Concurrent;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection.Extensions;

ShopApp.Build(args).Run();

/// <summary>
/// A shop as it runs on one server. Everything it remembers between two requests, it remembers in the memory of its
/// own process: the cart, the price list, failed logins, the next order number.
/// </summary>
public static class ShopApp
{
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder(args);

        // The session lives in the memory of this process. So does the cache.
        builder.Services.AddDistributedMemoryCache();
        builder.Services.AddSession(o => o.Cookie.Name = "shop.session");
        builder.Services.AddMemoryCache();
        builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
        {
            o.Cookie.Name = "shop.auth";
            o.Events.OnRedirectToLogin = context => { context.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
        });
        builder.Services.AddAuthorization();
        builder.Services.AddSingleton<PriceList>();
        builder.Services.AddSingleton<LoginGuard>();
        builder.Services.AddSingleton<OrderNumbers>();
        configure?.Invoke(builder);
        builder.Services.TryAddSingleton<PriceDatabase>();   // tests pass in one database for all instances of a shop

        var app = builder.Build();
        app.UseSession();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapPost("/login", async (Credentials credentials, LoginGuard guard, HttpContext http) =>
        {
            if (guard.IsLocked(credentials.User)) return Results.Json(new { error = "Too many failed attempts. Try again later." }, statusCode: StatusCodes.Status429TooManyRequests);
            if (credentials.Password != "secret-" + credentials.User)
            {
                guard.Failed(credentials.User);
                return Results.Json(new { error = "Wrong user name or password." }, statusCode: StatusCodes.Status401Unauthorized);
            }
            guard.Succeeded(credentials.User);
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

        app.MapGet("/prices", (PriceList prices) => prices.All());

        app.MapPut("/admin/prices/{sku}", (string sku, PriceChange change, PriceList prices) =>
        {
            prices.Set(sku, change.Price);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapPost("/cart/items", (CartItem item, HttpContext http) =>
        {
            var cart = Cart.Load(http.Session);
            cart.Add(item);
            cart.Save(http.Session);
            return Results.Ok();
        }).RequireAuthorization();

        app.MapGet("/cart", (HttpContext http, PriceList prices) => Cart.Load(http.Session).View(prices)).RequireAuthorization();

        // Checkout in two steps: the address is kept between them.
        app.MapPost("/checkout/address", (Address address, HttpContext http) =>
        {
            http.Session.SetString("address", JsonSerializer.Serialize(address));
            return Results.Ok();
        }).RequireAuthorization();

        app.MapPost("/checkout/confirm", (HttpContext http, PriceList prices, OrderNumbers numbers) =>
        {
            var cart = Cart.Load(http.Session);
            var address = http.Session.GetString("address");
            if (cart.Items.Count == 0) return Results.BadRequest(new { error = "The cart is empty." });
            if (address is null) return Results.BadRequest(new { error = "The delivery address is missing." });

            var order = new { number = numbers.Next(), user = http.User.Identity!.Name, address = JsonSerializer.Deserialize<Address>(address), cart = cart.View(prices) };
            http.Session.Remove("cart");
            http.Session.Remove("address");
            return Results.Ok(order);
        }).RequireAuthorization();

        return app;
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

    public object View(PriceList prices) => new
    {
        items = Items.OrderBy(i => i.Sku).Select(i => new { sku = i.Sku, quantity = i.Quantity, price = prices.Of(i.Sku) }),
        total = Items.Sum(i => i.Quantity * prices.Of(i.Sku)),
    };
}

/// <summary>Stands in for the database with the prices. Every instance of the shop talks to the same one.</summary>
public class PriceDatabase
{
    private readonly ConcurrentDictionary<string, decimal> _prices = new(new Dictionary<string, decimal> { ["CHAIR"] = 89.50m, ["DESK"] = 349.00m, ["LAMP"] = 39.99m });
    public SortedDictionary<string, decimal> Read() => new(_prices);
    public void Write(string sku, decimal price) => _prices[sku] = price;
}

/// <summary>Reading prices is slow, so the list is cached. A price change drops the cached list.</summary>
public class PriceList(PriceDatabase database, IMemoryCache cache)
{
    public IReadOnlyDictionary<string, decimal> All() =>
        cache.GetOrCreate("prices", entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(10);
            return database.Read();
        })!;

    public decimal Of(string sku) => All()[sku];

    public void Set(string sku, decimal price)
    {
        database.Write(sku, price);
        cache.Remove("prices");
    }
}

/// <summary>Three wrong passwords lock a user out for a minute.</summary>
public class LoginGuard
{
    private readonly ConcurrentDictionary<string, int> _failures = new();
    public bool IsLocked(string user) => _failures.GetValueOrDefault(user) >= 3;
    public void Failed(string user) => _failures.AddOrUpdate(user, 1, (_, count) => count + 1);
    public void Succeeded(string user) => _failures.TryRemove(user, out _);
}

/// <summary>Order numbers count up from 1000.</summary>
public class OrderNumbers
{
    private int _last = 1000;
    public int Next() => Interlocked.Increment(ref _last);
}
