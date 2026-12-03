using System.Net;
using System.Net.Http.Json;
using Xunit;

namespace Shop.Tests;

public sealed class Contract_Monolith() : Contract(Version.Monolith);

[Trait("Category", "FirstSplit")]
public sealed class Contract_FirstSplit() : Contract(Version.FirstSplit);

public sealed class Contract_ModularMonolith() : Contract(Version.ModularMonolith);

/// <summary>
/// What a client of the shop can see over HTTP. The scenarios do not know which version answers.
/// Demo data: CHAIR 49.90 (10 in stock), DESK 199.00 (2), LAMP 15.50 (100); customer C-1 with a credit limit
/// of 5000.00, C-2 with 100.00.
/// </summary>
public abstract class Contract(Version version) : IAsyncLifetime
{
    private ShopSystem _shop = null!;
    private HttpClient Http => _shop.Http;

    public async Task InitializeAsync() => _shop = await ShopSystem.StartAsync(version);
    public async Task DisposeAsync() => await _shop.DisposeAsync();

    // ---- catalog ----

    [Fact]
    public async Task Products_are_listed_with_price_and_stock()
    {
        var products = await Http.GetFromJsonAsync<List<Product>>("/api/products");
        Assert.Equal(["CHAIR", "DESK", "LAMP"], products!.Select(p => p.Sku));
        Assert.Equal(new Product("CHAIR", "Office chair", 49.90m, 10), products[0]);
    }

    [Fact]
    public async Task An_unknown_product_is_a_404()
    {
        Assert.Equal(HttpStatusCode.OK, (await Http.GetAsync("/api/products/DESK")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync("/api/products/SOFA")).StatusCode);
    }

    [Fact]
    public async Task A_product_can_be_added_once()
    {
        var shelf = new Product("SHELF", "Wall shelf", 35.00m, 7);
        var created = await Http.PostAsJsonAsync("/api/products", shelf);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(shelf, await Http.GetFromJsonAsync<Product>("/api/products/SHELF"));

        var again = await Http.PostAsJsonAsync("/api/products", shelf);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("product_exists", (await again.ReadAsync<Refusal>()).Error);
        Assert.Equal(4, (await Http.GetFromJsonAsync<List<Product>>("/api/products"))!.Count);
    }

    [Fact]
    public async Task Name_and_price_of_a_product_can_be_changed()
    {
        var changed = await Http.PutAsJsonAsync("/api/products/LAMP", new { name = "LED desk lamp", price = 17.25m });
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(new Product("LAMP", "LED desk lamp", 17.25m, 100), await Http.GetFromJsonAsync<Product>("/api/products/LAMP"));
        Assert.Equal(HttpStatusCode.NotFound, (await Http.PutAsJsonAsync("/api/products/SOFA", new { name = "Sofa", price = 1m })).StatusCode);
    }

    [Fact]
    public async Task A_product_that_was_never_ordered_can_be_deleted()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await Http.DeleteAsync("/api/products/LAMP")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync("/api/products/LAMP")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.DeleteAsync("/api/products/LAMP")).StatusCode);
    }

    [Fact]
    public async Task A_product_that_was_ordered_cannot_be_deleted()
    {
        var order = await (await Http.OrderAsync("C-1", ("LAMP", 1))).ReadAsync<Order>();

        var refused = await Http.DeleteAsync("/api/products/LAMP");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("product_in_use", (await refused.ReadAsync<Refusal>()).Error);
        Assert.Equal(HttpStatusCode.OK, (await Http.GetAsync("/api/products/LAMP")).StatusCode);
        Assert.Equal("Desk lamp", (await Http.GetFromJsonAsync<Order>($"/api/orders/{order.Id}"))!.Lines[0].Name);
    }

    // ---- placing an order ----

    [Fact]
    public async Task An_order_has_lines_with_names_and_prices_a_total_and_an_invoice()
    {
        var response = await Http.OrderAsync("C-1", ("CHAIR", 2), ("LAMP", 3));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var order = await response.ReadAsync<Order>();

        Assert.Equal("placed", order.Status);
        Assert.Equal("C-1", order.Customer);
        Assert.Equal(146.30m, order.Total);
        Assert.Equal([new OrderLine("CHAIR", "Office chair", 2, 49.90m), new OrderLine("LAMP", "Desk lamp", 3, 15.50m)], order.Lines);
        Assert.Matches("^INV-[0-9]{6}$", order.Invoice);
        Assert.Equal($"/api/orders/{order.Id}", response.Headers.Location!.OriginalString);

        var read = await Http.GetFromJsonAsync<Order>($"/api/orders/{order.Id}");
        Assert.Equal((order.Id, order.Customer, order.Status, order.Total, order.Invoice), (read!.Id, read.Customer, read.Status, read.Total, read.Invoice));
        Assert.Equal(order.Lines, read.Lines);
    }

    [Fact]
    public async Task An_order_takes_its_units_out_of_stock()
    {
        await Http.OrderAsync("C-1", ("CHAIR", 2), ("LAMP", 3));
        Assert.Equal(8, await Http.StockAsync("CHAIR"));
        Assert.Equal(97, await Http.StockAsync("LAMP"));
    }

    [Fact]
    public async Task The_invoice_of_an_order_is_open_and_has_its_total()
    {
        var order = await (await Http.OrderAsync("C-1", ("DESK", 1))).ReadAsync<Order>();
        var invoice = await Http.GetFromJsonAsync<Invoice>($"/api/invoices/{order.Invoice}");
        Assert.Equal(new Invoice(order.Invoice, order.Id, "C-1", 199.00m, "open"), invoice);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync("/api/invoices/INV-999999")).StatusCode);
    }

    [Fact]
    public async Task An_order_for_an_unknown_product_is_refused_and_changes_nothing()
    {
        var refused = await Http.OrderAsync("C-1", ("CHAIR", 1), ("SOFA", 1));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("unknown_product", (await refused.ReadAsync<Refusal>()).Error);
        await NothingHappenedAsync("C-1");
    }

    [Fact]
    public async Task An_order_for_more_than_is_in_stock_is_refused_and_changes_nothing()
    {
        var refused = await Http.OrderAsync("C-1", ("CHAIR", 1), ("DESK", 3));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("insufficient_stock", (await refused.ReadAsync<Refusal>()).Error);
        await NothingHappenedAsync("C-1");
    }

    [Fact]
    public async Task An_order_of_an_unknown_customer_is_refused_and_changes_nothing()
    {
        var refused = await Http.OrderAsync("C-404", ("CHAIR", 1));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal("unknown_customer", (await refused.ReadAsync<Refusal>()).Error);
        Assert.Equal(10, await Http.StockAsync("CHAIR"));
    }

    [Fact]
    public async Task An_order_over_the_credit_limit_is_refused_and_changes_nothing()
    {
        // C-2 may owe 100.00. Three chairs cost 149.70.
        var refused = await Http.OrderAsync("C-2", ("CHAIR", 3));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("credit_limit_exceeded", (await refused.ReadAsync<Refusal>()).Error);
        await NothingHappenedAsync("C-2");
    }

    [Fact]
    public async Task An_order_without_lines_is_refused()
    {
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await Http.OrderAsync("C-1")).StatusCode);
    }

    [Fact]
    public async Task An_order_keeps_the_price_it_was_placed_at()
    {
        var order = await (await Http.OrderAsync("C-1", ("LAMP", 2))).ReadAsync<Order>();
        await Http.PutAsJsonAsync("/api/products/LAMP", new { name = "Desk lamp", price = 99.00m });

        var read = await Http.GetFromJsonAsync<Order>($"/api/orders/{order.Id}");
        Assert.Equal(15.50m, read!.Lines[0].UnitPrice);
        Assert.Equal(31.00m, read.Total);
    }

    [Fact]
    public async Task An_order_shows_a_product_under_its_current_name()
    {
        var order = await (await Http.OrderAsync("C-1", ("LAMP", 2))).ReadAsync<Order>();
        await Http.PutAsJsonAsync("/api/products/LAMP", new { name = "LED desk lamp", price = 15.50m });
        Assert.Equal("LED desk lamp", (await Http.GetFromJsonAsync<Order>($"/api/orders/{order.Id}"))!.Lines[0].Name);
    }

    [Fact]
    public async Task The_orders_of_a_customer_are_listed_newest_first()
    {
        var first = await (await Http.OrderAsync("C-1", ("CHAIR", 1))).ReadAsync<Order>();
        var second = await (await Http.OrderAsync("C-1", ("LAMP", 2), ("DESK", 1))).ReadAsync<Order>();
        await Http.OrderAsync("C-2", ("LAMP", 1));

        var orders = await Http.GetFromJsonAsync<List<Order>>("/api/orders?customer=C-1");
        Assert.Equal([second.Id, first.Id], orders!.Select(o => o.Id));
        Assert.Equal(["Desk lamp", "Standing desk"], orders[0].Lines.Select(l => l.Name));
        Assert.Empty((await Http.GetFromJsonAsync<List<Order>>("/api/orders?customer=C-404"))!);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync("/api/orders/999")).StatusCode);
    }

    // ---- paying and cancelling ----

    [Fact]
    public async Task Paying_the_invoice_marks_the_order_as_paid()
    {
        var order = await (await Http.OrderAsync("C-1", ("DESK", 1))).ReadAsync<Order>();

        var paid = await Http.PostAsync($"/api/invoices/{order.Invoice}/pay", null);
        Assert.Equal(HttpStatusCode.OK, paid.StatusCode);
        Assert.Equal("paid", (await paid.ReadAsync<Invoice>()).Status);
        Assert.Equal("paid", (await Http.GetFromJsonAsync<Order>($"/api/orders/{order.Id}"))!.Status);
    }

    [Fact]
    public async Task An_invoice_cannot_be_paid_twice()
    {
        var order = await (await Http.OrderAsync("C-1", ("DESK", 1))).ReadAsync<Order>();
        await Http.PostAsync($"/api/invoices/{order.Invoice}/pay", null);

        var again = await Http.PostAsync($"/api/invoices/{order.Invoice}/pay", null);
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("invoice_paid", (await again.ReadAsync<Refusal>()).Error);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.PostAsync("/api/invoices/INV-999999/pay", null)).StatusCode);
    }

    [Fact]
    public async Task The_balance_of_a_customer_counts_open_invoices_only()
    {
        Assert.Equal(new Balance("C-1", 5000.00m, 0m), await Http.GetFromJsonAsync<Balance>("/api/customers/C-1/balance"));

        var desk = await (await Http.OrderAsync("C-1", ("DESK", 1))).ReadAsync<Order>();
        await Http.OrderAsync("C-1", ("CHAIR", 1));
        Assert.Equal(248.90m, (await Http.GetFromJsonAsync<Balance>("/api/customers/C-1/balance"))!.Open);

        await Http.PostAsync($"/api/invoices/{desk.Invoice}/pay", null);
        Assert.Equal(49.90m, (await Http.GetFromJsonAsync<Balance>("/api/customers/C-1/balance"))!.Open);
        Assert.Equal(HttpStatusCode.NotFound, (await Http.GetAsync("/api/customers/C-404/balance")).StatusCode);
    }

    [Fact]
    public async Task Cancelling_an_order_returns_the_stock_and_voids_the_invoice()
    {
        var order = await (await Http.OrderAsync("C-1", ("DESK", 2), ("LAMP", 5))).ReadAsync<Order>();

        var cancelled = await Http.PostAsync($"/api/orders/{order.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal("cancelled", (await cancelled.ReadAsync<Order>()).Status);
        Assert.Equal(2, await Http.StockAsync("DESK"));
        Assert.Equal(100, await Http.StockAsync("LAMP"));
        Assert.Equal("void", (await Http.GetFromJsonAsync<Invoice>($"/api/invoices/{order.Invoice}"))!.Status);
        Assert.Equal(0m, (await Http.GetFromJsonAsync<Balance>("/api/customers/C-1/balance"))!.Open);

        Assert.Equal(HttpStatusCode.Conflict, (await Http.PostAsync($"/api/orders/{order.Id}/cancel", null)).StatusCode);
        Assert.Equal(2, await Http.StockAsync("DESK"));
    }

    [Fact]
    public async Task A_paid_order_cannot_be_cancelled()
    {
        var order = await (await Http.OrderAsync("C-1", ("DESK", 1))).ReadAsync<Order>();
        await Http.PostAsync($"/api/invoices/{order.Invoice}/pay", null);

        var refused = await Http.PostAsync($"/api/orders/{order.Id}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("order_paid", (await refused.ReadAsync<Refusal>()).Error);
        Assert.Equal(1, await Http.StockAsync("DESK"));
        Assert.Equal("paid", (await Http.GetFromJsonAsync<Invoice>($"/api/invoices/{order.Invoice}"))!.Status);
    }

    // ---- several clients at once ----

    [Fact]
    public async Task Ten_clients_ordering_the_last_two_desks_get_two_orders()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Http.OrderAsync("C-1", ("DESK", 1))));

        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(8, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(0, await Http.StockAsync("DESK"));
        Assert.Equal(2, (await Http.GetFromJsonAsync<List<Order>>("/api/orders?customer=C-1"))!.Count);
        Assert.Equal(398.00m, (await Http.GetFromJsonAsync<Balance>("/api/customers/C-1/balance"))!.Open);
    }

    [Fact]
    public async Task Ten_orders_at_once_against_one_credit_limit_leave_one_order()
    {
        // C-2 may owe 100.00. Two chairs cost 99.80: the limit has room for exactly one such order.
        var responses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => Http.OrderAsync("C-2", ("CHAIR", 1), ("CHAIR", 1))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(9, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal(99.80m, (await Http.GetFromJsonAsync<Balance>("/api/customers/C-2/balance"))!.Open);
        Assert.Single((await Http.GetFromJsonAsync<List<Order>>("/api/orders?customer=C-2"))!);
        Assert.Equal(8, await Http.StockAsync("CHAIR"));
    }

    private async Task NothingHappenedAsync(string customer)
    {
        Assert.Equal(10, await Http.StockAsync("CHAIR"));
        Assert.Equal(2, await Http.StockAsync("DESK"));
        Assert.Empty((await Http.GetFromJsonAsync<List<Order>>($"/api/orders?customer={customer}"))!);
        Assert.Equal(0m, (await Http.GetFromJsonAsync<Balance>($"/api/customers/{customer}/balance"))!.Open);
    }
}
