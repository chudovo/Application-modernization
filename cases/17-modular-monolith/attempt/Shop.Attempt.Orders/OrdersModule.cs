using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.Attempt.Billing.Contracts;
using Shop.Attempt.Platform;

namespace Shop.Attempt.Orders;

public static class OrdersModule
{
    public static IServiceCollection AddOrdersModule(this IServiceCollection services, string connectionString)
    {
        services.AddSingleton(new OrdersDb(connectionString));
        services.AddScoped<OrderService>();
        services.AddScoped<IEventHandler<InvoicePaid>>(provider => provider.GetRequiredService<OrderService>());
        return services;
    }

    public static RouteGroupBuilder MapOrdersModule(this RouteGroupBuilder api)
    {
        api.MapPost("/orders", async (NewOrder order, OrderService orders) =>
        {
            var placed = await orders.PlaceAsync(order);
            return Results.Created($"/api/orders/{placed.Id}", placed);
        });
        api.MapGet("/orders/{id:long}", (long id, OrderService orders) => orders.GetAsync(id));
        api.MapGet("/orders", (string customer, OrderService orders) => orders.ListAsync(customer));
        api.MapPost("/orders/{id:long}/cancel", (long id, OrderService orders) => orders.CancelAsync(id));
        return api;
    }
}
