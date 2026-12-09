using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Xunit;
using Xunit.Abstractions;

namespace Split.Tests;

/// <summary>Numbers for the README, and what the first split leaves behind where it fails. Lines that start with RESULT are quoted there.</summary>
public sealed class Measurements(ITestOutputHelper output)
{
    [Theory(DisplayName = "M1 SQL commands and calls to the other service per request")]
    [InlineData(Version.SharedDatabase)]
    [InlineData(Version.FirstSplit)]
    [InlineData(Version.TwoDatabases)]
    public async Task Commands_per_request(Version version)
    {
        // The reader of the feed is slowed down to once an hour, so that only the requests are counted.
        await using var shop = await Deployment.StartAsync(version, pollMilliseconds: 3_600_000);
        var customers = new List<Customer>();
        for (var i = 0; i < 5; i++) customers.Add(await shop.NewCustomerAsync($"Customer {i}", 100_000m));
        for (var i = 0; i < 40; i++) await shop.OrderAsync(customers[i % 5].Id, 10m + i);

        var place = await CountAsync(() => shop.PlaceAsync(customers[0].Id, 5m));
        var read = await CountAsync(() => shop.Orders.GetAsync("/orders/7"));
        var list = await CountAsync(() => shop.Orders.GetAsync("/orders?pageSize=20"));
        var search = await CountAsync(() => shop.Orders.GetAsync("/orders?customer=customer%203&pageSize=20"));
        var report = await CountAsync(() => shop.Orders.GetAsync("/reports/top-customers?limit=5"));
        var block = await CountAsync(() => shop.Customers.PostAsync($"/customers/{customers[4].Id}/block", null));

        output.WriteLine($"RESULT {version}: SQL commands / calls between the services: place an order {place}, read an order {read}, " +
                         $"list 20 orders {list}, search by customer name {search}, report top 5 {report}, block a customer {block}");

        async Task<string> CountAsync(Func<Task<HttpResponseMessage>> request)
        {
            using var counter = new Counter();
            var response = await request();
            Assert.True(response.IsSuccessStatusCode, response.StatusCode.ToString());
            return $"{counter.Sql} / {counter.Http - 1}";   // one HTTP request is the one of the test
        }
    }

    [Fact(DisplayName = "M2 Two databases: how long a change of a customer takes to reach the orders")]
    public async Task Feed_delay()
    {
        await using var shop = await Deployment.StartAsync(Version.TwoDatabases);
        var customer = await shop.NewCustomerAsync("Meyer GmbH");
        var order = await shop.OrderAsync(customer.Id, 10m);

        var delays = new List<double>();
        for (var i = 1; i <= 40; i++)
        {
            var name = $"Meyer {i}";
            await shop.Customers.PutAsJsonAsync($"/customers/{customer.Id}", new { name, creditLimit = 1000m });
            var delay = await Client.EventuallyAsync(async () => (await shop.GetOrderAsync(order.Id)).Customer == name, "the name arrives");
            delays.Add(delay.TotalMilliseconds);
            await Task.Delay(37);   // not in step with the reader
        }
        delays.Sort();
        output.WriteLine($"RESULT two databases, feed read every 100 ms, 40 renames: visible in the orders after a median of {delays[20]:F0} ms, at most {delays[^1]:F0} ms");
        Assert.True(delays[^1] < 2000);
    }

    [Fact(DisplayName = "M3 First split: a block while the order service is down")]
    public async Task First_split_block_while_orders_are_down()
    {
        await using var shop = await Deployment.StartAsync(Version.FirstSplit);
        var customer = await shop.NewCustomerAsync("Meyer GmbH");
        var order = await shop.OrderAsync(customer.Id, 10m);

        await shop.OrdersService.StopAsync();
        var block = await shop.Customers.PostAsync($"/customers/{customer.Id}/block", null);
        await shop.OrdersService.StartAsync();
        await Task.Delay(2000);

        var status = (await shop.Customers.GetFromJsonAsync<Customer>($"/customers/{customer.Id}"))!.Status;
        var orderStatus = (await shop.GetOrderAsync(order.Id)).Status;
        output.WriteLine($"RESULT first split, block while the order service is down: answer {(int)block.StatusCode}, customer is '{status}', the order is '{orderStatus}' two seconds after the order service is back");
        Assert.Equal((HttpStatusCode.InternalServerError, "blocked", "open"), (block.StatusCode, status, orderStatus));
    }

    [Fact(DisplayName = "M4 First split: the order list while the customer service is down")]
    public async Task First_split_orders_while_customers_are_down()
    {
        await using var shop = await Deployment.StartAsync(Version.FirstSplit);
        var customer = await shop.NewCustomerAsync("Meyer GmbH");
        await shop.OrderAsync(customer.Id, 10m);

        await shop.CustomersService.StopAsync();
        var list = await shop.Orders.GetAsync("/orders");
        var place = await shop.PlaceAsync(customer.Id, 10m);
        output.WriteLine($"RESULT first split, customer service down: list orders {(int)list.StatusCode}, place an order {(int)place.StatusCode}");
        Assert.Equal((HttpStatusCode.InternalServerError, HttpStatusCode.InternalServerError), (list.StatusCode, place.StatusCode));
    }

    [Fact(DisplayName = "M5 First split: twenty orders at once against one credit limit, twenty rounds")]
    public async Task First_split_credit_limit()
    {
        await using var shop = await Deployment.StartAsync(Version.FirstSplit);
        var accepted = new List<int>();
        for (var round = 0; round < 20; round++)
        {
            var customer = await shop.NewCustomerAsync($"Customer {round}", 1000m);
            var responses = await Task.WhenAll(Enumerable.Range(1, 20).Select(i => shop.PlaceAsync(customer.Id, 300m, $"PO-{i}")));
            accepted.Add(responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        }
        output.WriteLine($"RESULT first split, credit limit 1000, twenty orders of 300 at once, 20 rounds: more than three accepted in {accepted.Count(a => a > 3)} rounds, " +
                         $"the most {accepted.Max()} orders ({accepted.Max() * 300} against the limit of 1000)");
        Assert.True(accepted.Max() > 3);
    }

    [Fact(DisplayName = "M6 First split: the search by customer name, page by page")]
    public async Task First_split_search()
    {
        await using var shop = await Deployment.StartAsync(Version.FirstSplit);
        var customers = new List<Customer>();
        foreach (var name in new[] { "Meyer GmbH", "Zeta Logistik", "Hans Meyer KG", "Alpha Bau", "Braun & Meyer", "Nord Handel" })
            customers.Add(await shop.NewCustomerAsync(name, 100_000m));
        int[] pattern = [0, 1, 1, 2, 3, 0, 3, 1, 2, 3, 4, 5];
        for (var i = 0; i < 60; i++) await shop.OrderAsync(customers[pattern[i % 12]].Id, 10m + i, $"PO-{i + 1}");

        var pages = new List<OrderPage>();
        for (var page = 1; page <= 6; page++) pages.Add((await shop.Orders.GetFromJsonAsync<OrderPage>($"/orders?customer=meyer&pageSize=10&page={page}"))!);
        output.WriteLine($"RESULT first split, search 'meyer' (25 of 60 orders), page size 10: total says {pages[0].Total}, " +
                         $"pages 1 to 6 have {string.Join(", ", pages.Select(p => p.Items.Count))} rows");
        Assert.Equal(60, pages[0].Total);
    }

    [Fact(DisplayName = "M7 Two databases: deleting a customer needs the order service")]
    public async Task Delete_needs_the_order_service()
    {
        await using var shop = await Deployment.StartAsync(Version.TwoDatabases);
        var customer = await shop.NewCustomerAsync("Meyer GmbH");

        await shop.OrdersService.StopAsync();
        await shop.Customers.DeleteAsync($"/customers/{customer.Id}").AssertRefusedAsync(HttpStatusCode.ServiceUnavailable, "order_service_unavailable");
        Assert.Equal(HttpStatusCode.OK, (await shop.Customers.GetAsync($"/customers/{customer.Id}")).StatusCode);

        await shop.OrdersService.StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await shop.Customers.DeleteAsync($"/customers/{customer.Id}")).StatusCode);
        output.WriteLine("RESULT two databases, delete a customer while the order service is down: 503, the customer stays; 204 when it is back");
    }

    [Fact(DisplayName = "M8 Two databases: an order placed in the moment after a block is put on hold when the block arrives")]
    public async Task Order_in_the_gap()
    {
        // The reader is slow here on purpose: one second between two looks at the feed.
        await using var shop = await Deployment.StartAsync(Version.TwoDatabases, pollMilliseconds: 1000);
        var customer = await shop.NewCustomerAsync("Meyer GmbH");
        await shop.OrderAsync(customer.Id, 10m);
        await Task.Delay(1200);

        await shop.Customers.PostAsync($"/customers/{customer.Id}/block", null);
        var inTheGap = await shop.PlaceAsync(customer.Id, 10m);
        Assert.Equal(HttpStatusCode.Created, inTheGap.StatusCode);   // the order service has not heard of the block yet
        var order = await inTheGap.ReadAsync<Order>();

        var delay = await Client.EventuallyAsync(async () => (await shop.GetOrderAsync(order.Id)).Status == "on_hold", "the order is put on hold");
        output.WriteLine($"RESULT two databases, feed read once a second: an order placed right after the block was accepted and put on hold {delay.TotalMilliseconds:F0} ms later");
    }
}
