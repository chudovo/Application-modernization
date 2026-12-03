using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.Billing;
using Shop.Billing.Contracts;
using Shop.Catalog;
using Shop.Catalog.Contracts;
using Shop.Orders;
using Shop.Platform;
using Xunit;

namespace Shop.Tests;

/// <summary>
/// Each module of the finished version started on its own: a database that holds only its schema, and stand-ins
/// for the contracts of the modules it calls. If a module still reached into a neighbour, it would not start here.
/// </summary>
public sealed class ModulesAlone
{
    private static async Task<ShopSystem> HostAsync(string script, Action<IServiceCollection> services, Action<RouteGroupBuilder> endpoints)
    {
        var shop = await ShopSystem.CreateDatabaseAsync("roles.sql", script);
        var builder = WebApplication.CreateBuilder();
        ShopSystem.Quiet(builder);
        builder.Services.AddShopPlatform(shop.ConnectionString("shop_app"));
        services(builder.Services);
        var app = builder.Build();
        endpoints(app.MapGroup("/api").InUnitOfWork());
        await shop.HostAsync(app);
        return shop;
    }

    private static async Task<List<string>> SchemasAsync(ShopSystem shop) =>
        await shop.AdminQueryAsync("SELECT nspname::text FROM pg_namespace WHERE nspname IN ('catalog', 'orders', 'billing')", row => row.GetString(0));

    private sealed class CatalogStandIn : ICatalog
    {
        public Task<IReadOnlyList<ReservedLine>> ReserveAsync(IReadOnlyList<Quantity> lines) =>
            Task.FromResult<IReadOnlyList<ReservedLine>>(lines.Select(l => new ReservedLine(l.Sku, "Stand-in " + l.Sku, l.Units, 10m)).ToList());
        public Task ReleaseAsync(IReadOnlyList<Quantity> lines) => Task.CompletedTask;
        public Task<IReadOnlyDictionary<string, string>> NamesAsync(IReadOnlyCollection<string> skus) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(skus.ToDictionary(sku => sku, sku => "Stand-in " + sku));
    }

    private sealed class BillingStandIn : IBilling
    {
        public Task<string> InvoiceAsync(long orderId, string customer, decimal amount) =>
            customer == "C-BROKE" ? throw new Refused(409, "credit_limit_exceeded") : Task.FromResult("INV-STAND-IN");
        public Task VoidAsync(long orderId) => Task.CompletedTask;
    }

    [Fact]
    public async Task Orders_run_without_the_catalog_and_without_billing()
    {
        await using var shop = await HostAsync("orders.sql",
            services => services.AddOrdersModule().AddScoped<ICatalog, CatalogStandIn>().AddScoped<IBilling, BillingStandIn>(),
            api => api.MapOrdersModule());
        Assert.Equal(["orders"], await SchemasAsync(shop));

        var placed = await shop.Http.OrderAsync("C-1", ("CHAIR", 2), ("LAMP", 1));
        Assert.Equal(HttpStatusCode.Created, placed.StatusCode);
        var order = await placed.ReadAsync<Order>();
        Assert.Equal(30m, order.Total);
        Assert.Equal("INV-STAND-IN", order.Invoice);

        var read = await shop.Http.GetFromJsonAsync<Order>($"/api/orders/{order.Id}");
        Assert.Equal([new OrderLine("CHAIR", "Stand-in CHAIR", 2, 10m), new OrderLine("LAMP", "Stand-in LAMP", 1, 10m)], read!.Lines);

        // A refusal by the stand-in rolls the order back, exactly as a refusal by the real billing module does.
        Assert.Equal(HttpStatusCode.Conflict, (await shop.Http.OrderAsync("C-BROKE", ("CHAIR", 1))).StatusCode);
        Assert.Empty((await shop.Http.GetFromJsonAsync<List<Order>>("/api/orders?customer=C-BROKE"))!);

        Assert.Equal(HttpStatusCode.OK, (await shop.Http.PostAsync($"/api/orders/{order.Id}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task The_catalog_runs_without_anybody_who_orders()
    {
        await using var shop = await HostAsync("catalog.sql", services => services.AddCatalogModule(), api => api.MapCatalogModule());
        Assert.Equal(["catalog"], await SchemasAsync(shop));

        Assert.Equal(3, (await shop.Http.GetFromJsonAsync<List<Product>>("/api/products"))!.Count);

        await using (var scope = shop.Services.CreateAsyncScope())
        {
            var reserved = await scope.ServiceProvider.GetRequiredService<ICatalog>().ReserveAsync([new Quantity("DESK", 2)]);
            Assert.Equal(new ReservedLine("DESK", "Standing desk", 2, 199.00m), reserved.Single());
            await scope.ServiceProvider.GetRequiredService<UnitOfWork>().CommitAsync();
        }
        Assert.Equal(0, await shop.Http.StockAsync("DESK"));

        // Nobody is registered to object, so the product can go.
        Assert.Equal(HttpStatusCode.NoContent, (await shop.Http.DeleteAsync("/api/products/DESK")).StatusCode);
    }

    [Fact]
    public async Task Billing_runs_without_orders_and_nobody_has_to_listen_to_its_events()
    {
        await using var shop = await HostAsync("billing.sql", services => services.AddBillingModule(), api => api.MapBillingModule());
        Assert.Equal(["billing"], await SchemasAsync(shop));

        string number;
        await using (var scope = shop.Services.CreateAsyncScope())
        {
            var billing = scope.ServiceProvider.GetRequiredService<IBilling>();
            number = await billing.InvoiceAsync(41, "C-2", 60m);
            await Assert.ThrowsAsync<Refused>(() => billing.InvoiceAsync(42, "C-2", 60m));   // 120.00 would be over the limit of 100.00
            await scope.ServiceProvider.GetRequiredService<UnitOfWork>().CommitAsync();
        }

        Assert.Equal(new Balance("C-2", 100.00m, 60m), await shop.Http.GetFromJsonAsync<Balance>("/api/customers/C-2/balance"));
        Assert.Equal(HttpStatusCode.OK, (await shop.Http.PostAsync($"/api/invoices/{number}/pay", null)).StatusCode);
        Assert.Equal(new Invoice(number, 41, "C-2", 60m, "paid"), await shop.Http.GetFromJsonAsync<Invoice>($"/api/invoices/{number}"));
    }
}
