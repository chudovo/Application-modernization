using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using StackExchange.Redis;
using Xunit;

namespace Shop.Tests;

/// <summary>What only matters once there are several instances that come and go.</summary>
public class CloudTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static async Task<HttpClient> SignedInWithADeskAsync(AfterShop shop)
    {
        var browser = shop.Running.NewBrowser();
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/login", new { user = "anna", password = "secret-anna" })).StatusCode);
        await browser.PostAsJsonAsync("/cart/items", new { sku = "DESK", quantity = 1 });
        return browser;
    }

    [Fact]
    public async Task Every_instance_is_replaced_and_the_customer_notices_nothing()
    {
        var shop = await AfterShop.StartAsync(servers: 2);
        await using var running = shop.Running;
        var browser = await SignedInWithADeskAsync(shop);

        // A deployment: both old instances go, two new ones come.
        await running.StopInstanceAsync(0);
        await running.StopInstanceAsync(0);
        await shop.AddServerAsync();
        await shop.AddServerAsync();

        for (var request = 0; request < 4; request++)
        {
            var cart = await browser.GetAsync("/cart");
            Assert.Equal(HttpStatusCode.OK, cart.StatusCode);   // still signed in: the new instances can read the old cookie
            Assert.Equal(349.00m, (await Json(cart)).GetProperty("total").GetDecimal());
        }
    }

    [Fact]
    public async Task An_instance_added_under_load_serves_existing_sessions_at_once()
    {
        var shop = await AfterShop.StartAsync(servers: 1);
        await using var running = shop.Running;
        var browser = await SignedInWithADeskAsync(shop);

        await shop.AddServerAsync();
        await shop.AddServerAsync();

        for (var request = 0; request < 6; request++)
            Assert.Equal(349.00m, (await Json(await browser.GetAsync("/cart"))).GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task The_cookies_carry_no_data_and_the_data_is_in_redis()
    {
        var shop = await AfterShop.StartAsync(servers: 2);
        await using var running = shop.Running;
        var browser = shop.Running.NewBrowser();
        var login = await browser.PostAsJsonAsync("/login", new { user = "anna", password = "secret-anna" });
        var added = await browser.PostAsJsonAsync("/cart/items", new { sku = "DESK", quantity = 1 });

        var cookies = login.Headers.GetValues("Set-Cookie").Concat(added.Headers.TryGetValues("Set-Cookie", out var more) ? more : []).ToList();
        Assert.DoesNotContain(cookies, cookie => cookie.Contains("DESK"));

        await using var redis = await ConnectionMultiplexer.ConnectAsync(AfterShop.Redis);
        var keys = redis.GetServer(redis.GetEndPoints()[0]).Keys(pattern: shop.Prefix + "*").Select(k => k.ToString()[shop.Prefix.Length..]).ToList();
        Assert.Contains("data-protection-keys", keys);
        Assert.Contains(keys, key => key.StartsWith("cache:"));   // the session
    }

    [Fact]
    public async Task Without_redis_the_instance_is_alive_not_ready_and_says_so_instead_of_showing_empty_carts()
    {
        var shop = new AfterShop();
        await using var running = shop.Running;
        await shop.AddServerAsync(redis: "127.0.0.1:1");   // nothing listens there
        var browser = shop.Running.NewBrowser();

        Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/healthz/live")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await browser.GetAsync("/healthz/ready")).StatusCode);

        var prices = await browser.GetAsync("/prices");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, prices.StatusCode);
        Assert.Equal("""{"error":"The shop cannot reach its session store right now."}""", await prices.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Failed_logins_on_different_instances_add_up()
    {
        var shop = await AfterShop.StartAsync(servers: 3);
        await using var running = shop.Running;
        var browser = shop.Running.NewBrowser();

        // Three wrong passwords, each to a different instance.
        for (var attempt = 0; attempt < 3; attempt++)
            await browser.PostAsJsonAsync("/login", new { user = "anna", password = "guess" });

        await using var redis = await ConnectionMultiplexer.ConnectAsync(AfterShop.Redis);
        Assert.Equal(3, (long)await redis.GetDatabase().StringGetAsync(shop.Prefix + "login-failures:anna"));
        Assert.True(await redis.GetDatabase().KeyTimeToLiveAsync(shop.Prefix + "login-failures:anna") <= TimeSpan.FromMinutes(1));   // and the lock ends by itself
    }
}
