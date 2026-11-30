using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Shop.Tests;

/// <summary>
/// What a customer does in the shop, over HTTP, with a browser that keeps cookies. A subclass decides what the
/// browser talks to: one instance of the shop, or several behind a load balancer.
/// </summary>
public abstract class Scenarios : IAsyncLifetime
{
    protected abstract Task<RunningShop> StartAsync();

    private RunningShop _shop = null!;
    public async Task InitializeAsync() => _shop = await StartAsync();
    public async Task DisposeAsync() => await _shop.DisposeAsync();

    private static async Task<JsonElement> Json(HttpResponseMessage response) => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private async Task<HttpClient> SignedInAsync(string user)
    {
        var browser = _shop.NewBrowser();
        var response = await browser.PostAsJsonAsync("/login", new { user, password = "secret-" + user });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return browser;
    }

    [Fact]
    public async Task A_customer_who_signed_in_stays_signed_in()
    {
        var browser = await SignedInAsync("anna");

        for (var request = 0; request < 4; request++)
        {
            var me = await browser.GetAsync("/me");
            Assert.Equal(HttpStatusCode.OK, me.StatusCode);
            Assert.Equal("anna", (await Json(me)).GetProperty("user").GetString());
        }
    }

    [Fact]
    public async Task Items_added_one_after_another_are_all_in_the_cart()
    {
        var browser = await SignedInAsync("anna");

        await browser.PostAsJsonAsync("/cart/items", new { sku = "CHAIR", quantity = 2 });
        await browser.PostAsJsonAsync("/cart/items", new { sku = "LAMP", quantity = 1 });
        await browser.PostAsJsonAsync("/cart/items", new { sku = "CHAIR", quantity = 1 });

        var cart = await Json(await browser.GetAsync("/cart"));
        Assert.Equal(["CHAIR x3", "LAMP x1"], cart.GetProperty("items").EnumerateArray().Select(i => $"{i.GetProperty("sku").GetString()} x{i.GetProperty("quantity").GetInt32()}"));
        Assert.Equal(308.49m, cart.GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Two_customers_have_two_carts()
    {
        var anna = await SignedInAsync("anna");
        var bernd = await SignedInAsync("bernd");

        await anna.GetAsync("/prices");   // one of them looks around first, so that they do not take turns neatly
        await anna.PostAsJsonAsync("/cart/items", new { sku = "DESK", quantity = 1 });
        await bernd.PostAsJsonAsync("/cart/items", new { sku = "LAMP", quantity = 2 });

        for (var request = 0; request < 3; request++)
        {
            Assert.Equal(349.00m, (await Json(await anna.GetAsync("/cart"))).GetProperty("total").GetDecimal());
            Assert.Equal(79.98m, (await Json(await bernd.GetAsync("/cart"))).GetProperty("total").GetDecimal());
        }
    }

    [Fact]
    public async Task Checkout_in_two_steps_keeps_the_address_and_empties_the_cart()
    {
        var browser = await SignedInAsync("anna");
        await browser.PostAsJsonAsync("/cart/items", new { sku = "DESK", quantity = 1 });

        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsJsonAsync("/checkout/address", new { street = "Speicherstraße 12", city = "Hamburg" })).StatusCode);
        var confirmed = await browser.PostAsync("/checkout/confirm", null);

        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var order = await Json(confirmed);
        Assert.Equal("anna", order.GetProperty("user").GetString());
        Assert.Equal("Hamburg", order.GetProperty("address").GetProperty("city").GetString());
        Assert.Equal(349.00m, order.GetProperty("cart").GetProperty("total").GetDecimal());
        Assert.Equal(0, (await Json(await browser.GetAsync("/cart"))).GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task A_changed_price_is_the_price_everywhere_at_once()
    {
        var browser = await SignedInAsync("anna");
        await browser.PostAsJsonAsync("/cart/items", new { sku = "LAMP", quantity = 2 });
        for (var request = 0; request < 4; request++) await browser.GetAsync("/prices");   // every instance has read the list

        await browser.PutAsJsonAsync("/admin/prices/LAMP", new { price = 45.00m });

        for (var request = 0; request < 4; request++)
            Assert.Equal(45.00m, (await Json(await browser.GetAsync("/prices"))).GetProperty("LAMP").GetDecimal());
        Assert.Equal(90.00m, (await Json(await browser.GetAsync("/cart"))).GetProperty("total").GetDecimal());
    }

    [Fact]
    public async Task Three_wrong_passwords_lock_the_account_even_for_the_right_one()
    {
        var browser = _shop.NewBrowser();

        for (var attempt = 0; attempt < 3; attempt++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.PostAsJsonAsync("/login", new { user = "anna", password = "guess-" + attempt })).StatusCode);

        // From now on every attempt is refused, whichever password it carries.
        for (var attempt = 0; attempt < 4; attempt++)
            Assert.Equal(HttpStatusCode.TooManyRequests, (await browser.PostAsJsonAsync("/login", new { user = "anna", password = "secret-anna" })).StatusCode);
    }

    [Fact]
    public async Task Twenty_orders_get_twenty_different_numbers()
    {
        var numbers = await Task.WhenAll(Enumerable.Range(1, 20).Select(async n =>
        {
            var browser = await SignedInAsync("customer" + n);
            await browser.PostAsJsonAsync("/cart/items", new { sku = "LAMP", quantity = 1 });
            await browser.PostAsJsonAsync("/checkout/address", new { street = "Street " + n, city = "City" });
            var confirmed = await browser.PostAsync("/checkout/confirm", null);
            Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
            return (await Json(confirmed)).GetProperty("number").GetInt32();
        }));

        Assert.Equal(20, numbers.Distinct().Count());
    }

    [Fact]
    public async Task Signing_out_ends_the_session()
    {
        var browser = await SignedInAsync("anna");
        await browser.PostAsJsonAsync("/cart/items", new { sku = "DESK", quantity = 1 });

        await browser.PostAsync("/logout", null);

        for (var request = 0; request < 4; request++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await browser.GetAsync("/cart")).StatusCode);
    }
}
