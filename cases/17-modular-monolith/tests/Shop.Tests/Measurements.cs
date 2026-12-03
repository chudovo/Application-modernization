using System.Net;
using System.Net.Http.Json;
using Xunit;
using Xunit.Abstractions;

namespace Shop.Tests;

/// <summary>What the first split does where the contract fails, and what each version costs in database commands.</summary>
public sealed class Measurements(ITestOutputHelper output)
{
    [Fact]
    public async Task First_split_a_refused_order_keeps_the_stock_it_reserved()
    {
        await using var shop = await ShopSystem.StartAsync(Version.FirstSplit);

        Assert.Equal(HttpStatusCode.Conflict, (await shop.Http.OrderAsync("C-2", ("CHAIR", 3))).StatusCode);

        Assert.Equal(7, await shop.Http.StockAsync("CHAIR"));   // three chairs left the stock
        Assert.Empty((await shop.Http.GetFromJsonAsync<List<Order>>("/api/orders?customer=C-2"))!);   // and no order says where they went
    }

    [Fact]
    public async Task First_split_ten_orders_against_one_credit_limit_empty_the_shelf()
    {
        await using var shop = await ShopSystem.StartAsync(Version.FirstSplit);

        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => shop.Http.OrderAsync("C-2", ("CHAIR", 1), ("CHAIR", 1))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.True(await shop.Http.StockAsync("CHAIR") < 8);
        output.WriteLine($"RESULT first split, ten orders against one credit limit: 1 order for 2 chairs, {10 - await shop.Http.StockAsync("CHAIR")} chairs gone from stock");
    }

    [Fact]
    public async Task First_split_a_product_with_orders_can_be_deleted()
    {
        await using var shop = await ShopSystem.StartAsync(Version.FirstSplit);
        var order = await (await shop.Http.OrderAsync("C-1", ("LAMP", 1))).ReadAsync<Order>();

        Assert.Equal(HttpStatusCode.NoContent, (await shop.Http.DeleteAsync("/api/products/LAMP")).StatusCode);
        Assert.Equal("(deleted product)", (await shop.Http.GetFromJsonAsync<Order>($"/api/orders/{order.Id}"))!.Lines[0].Name);
    }

    [Theory]
    [InlineData(Version.Monolith)]
    [InlineData(Version.FirstSplit)]
    [InlineData(Version.ModularMonolith)]
    public async Task Database_commands_per_request(Version version)
    {
        await using var shop = await ShopSystem.StartAsync(version);
        // Enough stock for twenty orders of three lines each.
        foreach (var sku in new[] { "A", "B", "C" })
            await shop.Http.PostAsJsonAsync("/api/products", new Product(sku, "Product " + sku, 1.00m, 1000));
        for (var i = 0; i < 19; i++) await shop.Http.OrderAsync("C-1", ("A", 1), ("B", 1), ("C", 1));

        var place = await CountAsync(() => shop.Http.OrderAsync("C-1", ("A", 1), ("B", 1), ("C", 1)));
        var one = await CountAsync(() => shop.Http.GetAsync("/api/orders/1"));
        var list = await CountAsync(async () =>
        {
            var response = await shop.Http.GetAsync("/api/orders?customer=C-1");
            Assert.Equal(20, (await response.ReadAsync<List<Order>>()).Count);
            return response;
        });
        var pay = await CountAsync(() => shop.Http.PostAsync("/api/invoices/INV-000001/pay", null));

        output.WriteLine($"RESULT database commands, {version}: place an order of 3 lines {place}, read one order {one}, list 20 orders {list}, pay an invoice {pay}");

        if (version == Version.ModularMonolith)
        {
            Assert.Equal(one, list);        // the number of commands does not grow with the number of orders
            Assert.True(list <= 2);
        }
        if (version == Version.FirstSplit) Assert.True(list > 60);   // one command for every order line
    }

    private static async Task<int> CountAsync(Func<Task<HttpResponseMessage>> request)
    {
        using var counter = new CommandCounter();
        var response = await request();
        Assert.True(response.IsSuccessStatusCode, response.StatusCode.ToString());
        return counter.Count;
    }
}
