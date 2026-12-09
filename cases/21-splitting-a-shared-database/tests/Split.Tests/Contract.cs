using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace Split.Tests;

public sealed class Contract_SharedDatabase() : Contract(Version.SharedDatabase);

[Trait("Category", "FirstSplit")]
public sealed class Contract_FirstSplit() : Contract(Version.FirstSplit);

public sealed class Contract_TwoDatabases() : Contract(Version.TwoDatabases);

/// <summary>
/// What the users of the two applications can see over HTTP. The scenarios do not know which version answers,
/// or how many databases there are. Where an effect crosses from one application to the other, the scenario
/// waits for it (EventuallyAsync) instead of expecting it in the same instant.
/// </summary>
public abstract class Contract(Version version) : IAsyncLifetime
{
    private Deployment _shop = null!;

    public async Task InitializeAsync() => _shop = await Deployment.StartAsync(version);
    public async Task DisposeAsync() => await _shop.DisposeAsync();

    // ---- customers ----

    [Fact(DisplayName = "01 A customer is created and can be read")]
    public async Task Customer_is_created()
    {
        var created = await _shop.NewCustomerAsync("Meyer GmbH", 2500m);
        Assert.Equal(("Meyer GmbH", 2500m, "active"), (created.Name, created.CreditLimit, created.Status));
        Assert.Equal(created, await _shop.Customers.GetFromJsonAsync<Customer>($"/customers/{created.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await _shop.Customers.GetAsync("/customers/999999")).StatusCode);
    }

    [Fact(DisplayName = "02 An e-mail address can be used once")]
    public async Task Email_is_unique()
    {
        var customer = new { name = "Meyer GmbH", email = "office@meyer.example", creditLimit = 100m };
        Assert.Equal(HttpStatusCode.Created, (await _shop.Customers.PostAsJsonAsync("/customers", customer)).StatusCode);
        await _shop.Customers.PostAsJsonAsync("/customers", customer with { name = "Another Meyer" }).AssertRefusedAsync(HttpStatusCode.Conflict, "email_taken");
    }

    [Fact(DisplayName = "03 Name and credit limit of a customer can be changed")]
    public async Task Customer_is_changed()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var changed = await _shop.Customers.PutAsJsonAsync($"/customers/{customer.Id}", new { name = "Meyer AG", creditLimit = 3000m });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(customer with { Name = "Meyer AG", CreditLimit = 3000m }, await _shop.Customers.GetFromJsonAsync<Customer>($"/customers/{customer.Id}"));
        Assert.Equal(HttpStatusCode.NotFound, (await _shop.Customers.PutAsJsonAsync("/customers/999999", new { name = "Nobody", creditLimit = 1m })).StatusCode);
    }

    [Fact(DisplayName = "04 A customer without orders can be deleted")]
    public async Task Customer_without_orders_is_deleted()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        Assert.Equal(HttpStatusCode.NoContent, (await _shop.Customers.DeleteAsync($"/customers/{customer.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _shop.Customers.GetAsync($"/customers/{customer.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _shop.Customers.DeleteAsync($"/customers/{customer.Id}")).StatusCode);
    }

    [Fact(DisplayName = "05 A customer with orders cannot be deleted, even if the orders are finished")]
    public async Task Customer_with_orders_stays()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var order = await _shop.OrderAsync(customer.Id, 100m);
        await _shop.Orders.PostAsync($"/orders/{order.Id}/deliver", null);

        await _shop.Customers.DeleteAsync($"/customers/{customer.Id}").AssertRefusedAsync(HttpStatusCode.Conflict, "customer_has_orders");
        Assert.Equal(HttpStatusCode.OK, (await _shop.Customers.GetAsync($"/customers/{customer.Id}")).StatusCode);
        Assert.Equal("Meyer GmbH", (await _shop.GetOrderAsync(order.Id)).Customer);
    }

    // ---- orders ----

    [Fact(DisplayName = "06 An order is placed and shows the name of the customer")]
    public async Task Order_is_placed()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var order = await _shop.OrderAsync(customer.Id, 129.90m, "PO-7");
        Assert.Equal(new Order(order.Id, customer.Id, "Meyer GmbH", "PO-7", 129.90m, "open"), order);
        Assert.Equal(order, await _shop.GetOrderAsync(order.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await _shop.Orders.GetAsync("/orders/999999")).StatusCode);
    }

    [Fact(DisplayName = "07 An order for an unknown customer is refused and nothing is stored")]
    public async Task Unknown_customer()
    {
        await _shop.PlaceAsync(999999, 10m).AssertRefusedAsync(HttpStatusCode.UnprocessableEntity, "unknown_customer");
        Assert.Equal(0, (await _shop.Orders.GetFromJsonAsync<OrderPage>("/orders"))!.Total);
    }

    [Fact(DisplayName = "08 An order for a deleted customer is refused")]
    public async Task Deleted_customer()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        Assert.Equal(HttpStatusCode.NoContent, (await _shop.Customers.DeleteAsync($"/customers/{customer.Id}")).StatusCode);
        await _shop.PlaceAsync(customer.Id, 10m).AssertRefusedAsync(HttpStatusCode.UnprocessableEntity, "unknown_customer");
    }

    [Fact(DisplayName = "09 A blocked customer cannot order")]
    public async Task Blocked_customer()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var order = await _shop.OrderAsync(customer.Id, 10m);

        Assert.Equal(HttpStatusCode.OK, (await _shop.Customers.PostAsync($"/customers/{customer.Id}/block", null)).StatusCode);
        await Client.EventuallyAsync(async () => (await _shop.GetOrderAsync(order.Id)).Status == "on_hold", "the block reaches the orders");

        await _shop.PlaceAsync(customer.Id, 10m).AssertRefusedAsync(HttpStatusCode.UnprocessableEntity, "customer_blocked");
    }

    [Fact(DisplayName = "10 Open orders count against the credit limit")]
    public async Task Credit_limit()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH", 1000m);
        await _shop.OrderAsync(customer.Id, 600m);
        await _shop.PlaceAsync(customer.Id, 400.01m).AssertRefusedAsync(HttpStatusCode.UnprocessableEntity, "credit_limit_exceeded");
        await _shop.OrderAsync(customer.Id, 400m);
        Assert.Equal(2, (await _shop.Orders.GetFromJsonAsync<OrderPage>("/orders"))!.Total);
    }

    [Fact(DisplayName = "11 A cancelled or delivered order no longer counts against the credit limit")]
    public async Task Finished_orders_free_credit()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH", 1000m);
        var first = await _shop.OrderAsync(customer.Id, 600m);
        var second = await _shop.OrderAsync(customer.Id, 400m);
        await _shop.PlaceAsync(customer.Id, 1m).AssertRefusedAsync(HttpStatusCode.UnprocessableEntity, "credit_limit_exceeded");

        Assert.Equal("cancelled", (await (await _shop.Orders.PostAsync($"/orders/{first.Id}/cancel", null)).ReadAsync<Order>()).Status);
        Assert.Equal("delivered", (await (await _shop.Orders.PostAsync($"/orders/{second.Id}/deliver", null)).ReadAsync<Order>()).Status);
        await _shop.Orders.PostAsync($"/orders/{first.Id}/deliver", null).AssertRefusedAsync(HttpStatusCode.Conflict, "order_is_finished");
        await _shop.OrderAsync(customer.Id, 1000m);
    }

    [Fact(DisplayName = "12 Twenty orders at once against one credit limit: three fit, three are accepted")]
    public async Task Credit_limit_under_concurrency()
    {
        // Twice, with two customers: the first rush meets connection pools that are still being filled, and
        // requests that arrive one by one prove nothing.
        foreach (var name in new[] { "Meyer GmbH", "Alpha Bau" })
        {
            var customer = await _shop.NewCustomerAsync(name, 1000m);
            var responses = await Task.WhenAll(Enumerable.Range(1, 20).Select(i => _shop.PlaceAsync(customer.Id, 300m, $"PO-{i}")));

            Assert.Equal(3, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
            Assert.Equal(17, responses.Count(r => r.StatusCode == HttpStatusCode.UnprocessableEntity));
            var orders = (await _shop.Orders.GetFromJsonAsync<OrderPage>("/orders?pageSize=100"))!.Items.Where(o => o.CustomerId == customer.Id);
            Assert.Equal(900m, orders.Sum(o => o.Total));
        }
    }

    // ---- the order list of the back office ----

    /// <summary>Six customers, three of them called Meyer, and 60 orders: the customers take turns, 25 orders belong to a Meyer.</summary>
    private async Task<List<Customer>> SixtyOrdersAsync()
    {
        var customers = new List<Customer>();
        foreach (var name in new[] { "Meyer GmbH", "Zeta Logistik", "Hans Meyer KG", "Alpha Bau", "Braun & Meyer", "Nord Handel" })
            customers.Add(await _shop.NewCustomerAsync(name, 100_000m));
        // In every round of 12 orders: 2 + 3 + 2 + 3 + 1 + 1, so that pages mix customers. 5 of 12 are Meyers.
        int[] pattern = [0, 1, 1, 2, 3, 0, 3, 1, 2, 3, 4, 5];
        for (var i = 0; i < 60; i++) await _shop.OrderAsync(customers[pattern[i % 12]].Id, 10m + i, $"PO-{i + 1}");
        return customers;
    }

    [Fact(DisplayName = "13 The order list is newest first, in pages, with the total")]
    public async Task List_in_pages()
    {
        await SixtyOrdersAsync();
        var first = (await _shop.Orders.GetFromJsonAsync<OrderPage>("/orders?pageSize=25"))!;
        var third = (await _shop.Orders.GetFromJsonAsync<OrderPage>("/orders?pageSize=25&page=3"))!;
        Assert.Equal(60, first.Total);
        Assert.Equal(Enumerable.Range(0, 25).Select(i => $"PO-{60 - i}"), first.Items.Select(o => o.Reference));
        Assert.Equal(Enumerable.Range(0, 10).Select(i => $"PO-{10 - i}"), third.Items.Select(o => o.Reference));
        Assert.Equal("Nord Handel", first.Items[0].Customer);
    }

    [Fact(DisplayName = "14 The order list finds orders by the name of the customer, across pages")]
    public async Task List_search_by_customer_name()
    {
        await SixtyOrdersAsync();
        var pages = new List<OrderPage>();
        for (var page = 1; page <= 3; page++) pages.Add((await _shop.Orders.GetFromJsonAsync<OrderPage>($"/orders?customer=meyer&pageSize=10&page={page}"))!);

        Assert.All(pages, page => Assert.Equal(25, page.Total));
        Assert.Equal([10, 10, 5], pages.Select(p => p.Items.Count));
        Assert.All(pages.SelectMany(p => p.Items), order => Assert.Contains("Meyer", order.Customer));
        Assert.Equal(25, pages.SelectMany(p => p.Items).Select(o => o.Id).Distinct().Count());
    }

    [Fact(DisplayName = "15 The order list can be sorted by the name of the customer, across pages")]
    public async Task List_sorted_by_customer_name()
    {
        await SixtyOrdersAsync();
        var all = new List<Order>();
        for (var page = 1; page <= 3; page++) all.AddRange((await _shop.Orders.GetFromJsonAsync<OrderPage>($"/orders?sort=customer&pageSize=20&page={page}"))!.Items);

        Assert.Equal(60, all.Count);
        Assert.Equal(all.OrderBy(o => o.Customer, StringComparer.Ordinal).ThenBy(o => o.Id).Select(o => o.Id), all.Select(o => o.Id));
        Assert.Equal("Alpha Bau", all[0].Customer);
        Assert.Equal("Zeta Logistik", all[^1].Customer);
    }

    [Fact(DisplayName = "16 A new name of a customer shows in the orders and can be searched for")]
    public async Task Rename_shows_in_orders()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var order = await _shop.OrderAsync(customer.Id, 10m);

        await _shop.Customers.PutAsJsonAsync($"/customers/{customer.Id}", new { name = "Meyer & Partner AG", creditLimit = 1000m });

        await Client.EventuallyAsync(async () => (await _shop.GetOrderAsync(order.Id)).Customer == "Meyer & Partner AG", "the new name reaches the orders");
        Assert.Equal(1, (await _shop.Orders.GetFromJsonAsync<OrderPage>("/orders?customer=partner"))!.Total);
        Assert.Equal(0, (await _shop.Orders.GetFromJsonAsync<OrderPage>("/orders?customer=gmbh"))!.Total);
    }

    [Fact(DisplayName = "17 Blocking a customer puts the open orders on hold, unblocking releases them")]
    public async Task Block_holds_open_orders()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var other = await _shop.NewCustomerAsync("Alpha Bau");
        var delivered = await _shop.OrderAsync(customer.Id, 10m);
        var cancelled = await _shop.OrderAsync(customer.Id, 10m);
        var open1 = await _shop.OrderAsync(customer.Id, 10m);
        var open2 = await _shop.OrderAsync(customer.Id, 10m);
        var foreign = await _shop.OrderAsync(other.Id, 10m);
        await _shop.Orders.PostAsync($"/orders/{delivered.Id}/deliver", null);
        await _shop.Orders.PostAsync($"/orders/{cancelled.Id}/cancel", null);

        var blocked = await _shop.Customers.PostAsync($"/customers/{customer.Id}/block", null);
        Assert.Equal("blocked", (await blocked.ReadAsync<Customer>()).Status);
        await Client.EventuallyAsync(async () => (await StatusesAsync()).SequenceEqual(["delivered", "cancelled", "on_hold", "on_hold", "open"]), "open orders are on hold");

        var unblocked = await _shop.Customers.PostAsync($"/customers/{customer.Id}/unblock", null);
        Assert.Equal("active", (await unblocked.ReadAsync<Customer>()).Status);
        await Client.EventuallyAsync(async () => (await StatusesAsync()).SequenceEqual(["delivered", "cancelled", "open", "open", "open"]), "orders are released");

        async Task<List<string>> StatusesAsync()
        {
            var statuses = new List<string>();
            foreach (var order in new[] { delivered, cancelled, open1, open2, foreign }) statuses.Add((await _shop.GetOrderAsync(order.Id)).Status);
            return statuses;
        }
    }

    [Fact(DisplayName = "18 The report names the customers with the highest revenue")]
    public async Task Report_top_customers()
    {
        var meyer = await _shop.NewCustomerAsync("Meyer GmbH", 10_000m);
        var alpha = await _shop.NewCustomerAsync("Alpha Bau", 10_000m);
        var zeta = await _shop.NewCustomerAsync("Zeta Logistik", 10_000m);
        await _shop.OrderAsync(meyer.Id, 100m);
        await _shop.OrderAsync(meyer.Id, 250.50m);
        await _shop.OrderAsync(alpha.Id, 900m);
        var cancelled = await _shop.OrderAsync(zeta.Id, 5000m);
        await _shop.OrderAsync(zeta.Id, 20m);
        await _shop.Orders.PostAsync($"/orders/{cancelled.Id}/cancel", null);

        var report = await _shop.Orders.GetFromJsonAsync<List<TopCustomer>>("/reports/top-customers?limit=2");
        Assert.Equal([new TopCustomer(alpha.Id, "Alpha Bau", 1, 900m), new TopCustomer(meyer.Id, "Meyer GmbH", 2, 350.50m)], report);
    }

    // ---- two applications, not one ----

    [Fact(DisplayName = "19 While the customer application is down, orders are listed, read and placed")]
    public async Task Orders_work_without_the_customer_application()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var order = await _shop.OrderAsync(customer.Id, 10m);

        await _shop.CustomersService.StopAsync();
        try
        {
            var list = await _shop.Orders.GetAsync("/orders?customer=meyer");
            Assert.Equal(HttpStatusCode.OK, list.StatusCode);
            Assert.Equal(["Meyer GmbH"], (await list.ReadAsync<OrderPage>()).Items.Select(o => o.Customer));
            Assert.Equal(HttpStatusCode.OK, (await _shop.Orders.GetAsync($"/orders/{order.Id}")).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await _shop.PlaceAsync(customer.Id, 20m)).StatusCode);
        }
        finally { await _shop.CustomersService.StartAsync(); }
    }

    [Fact(DisplayName = "20 While the order application is down, a customer is renamed and blocked; the orders follow when it is back")]
    public async Task Customers_work_without_the_order_application()
    {
        var customer = await _shop.NewCustomerAsync("Meyer GmbH");
        var order = await _shop.OrderAsync(customer.Id, 10m);

        await _shop.OrdersService.StopAsync();
        try
        {
            Assert.Equal(HttpStatusCode.OK, (await _shop.Customers.PutAsJsonAsync($"/customers/{customer.Id}", new { name = "Meyer AG", creditLimit = 1000m })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await _shop.Customers.PostAsync($"/customers/{customer.Id}/block", null)).StatusCode);
        }
        finally { await _shop.OrdersService.StartAsync(); }

        await Client.EventuallyAsync(async () => await _shop.GetOrderAsync(order.Id) is { Status: "on_hold", Customer: "Meyer AG" }, "the orders follow", seconds: 5);
    }
}
