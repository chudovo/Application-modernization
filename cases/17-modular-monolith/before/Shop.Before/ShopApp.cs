using Npgsql;
using Shop.Before.Services;

namespace Shop.Before;

public record NewProduct(string Sku, string Name, decimal Price, int Stock);
public record ProductChange(string Name, decimal Price);
public record NewOrder(string Customer, List<NewOrderLine> Lines);
public record NewOrderLine(string Sku, int Quantity);

public static class ShopApp
{
    public static WebApplication Build(string connectionString, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddSingleton(NpgsqlDataSource.Create(connectionString));
        builder.Services.AddSingleton<ProductService>();
        builder.Services.AddSingleton<OrderService>();
        builder.Services.AddSingleton<InvoiceService>();
        configure?.Invoke(builder);

        var app = builder.Build();
        var api = app.MapGroup("/api").AddEndpointFilter(async (context, next) =>
        {
            try { return await next(context); }
            catch (Refused refused) { return Results.Json(new { error = refused.Error }, statusCode: refused.Status); }
        });

        api.MapGet("/products", (ProductService products) => products.ListAsync());
        api.MapGet("/products/{sku}", (string sku, ProductService products) => products.GetAsync(sku));
        api.MapPost("/products", async (NewProduct product, ProductService products) =>
            Results.Created($"/api/products/{product.Sku}", await products.AddAsync(product)));
        api.MapPut("/products/{sku}", (string sku, ProductChange change, ProductService products) => products.ChangeAsync(sku, change));
        api.MapDelete("/products/{sku}", async (string sku, ProductService products) =>
        {
            await products.DeleteAsync(sku);
            return Results.NoContent();
        });

        api.MapPost("/orders", async (NewOrder order, OrderService orders) =>
        {
            var placed = await orders.PlaceAsync(order);
            return Results.Created($"/api/orders/{placed.Id}", placed);
        });
        api.MapGet("/orders/{id:long}", (long id, OrderService orders) => orders.GetAsync(id));
        api.MapGet("/orders", (string customer, OrderService orders) => orders.ListAsync(customer));
        api.MapPost("/orders/{id:long}/cancel", (long id, OrderService orders) => orders.CancelAsync(id));

        api.MapGet("/invoices/{number}", (string number, InvoiceService invoices) => invoices.GetAsync(number));
        api.MapPost("/invoices/{number}/pay", (string number, InvoiceService invoices) => invoices.PayAsync(number));
        api.MapGet("/customers/{id}/balance", (string id, InvoiceService invoices) => invoices.BalanceAsync(id));
        return app;
    }
}

/// <summary>A request the shop refuses: the HTTP status and a short code for the client.</summary>
public sealed class Refused(int status, string error) : Exception(error)
{
    public int Status { get; } = status;
    public string Error { get; } = error;
}
