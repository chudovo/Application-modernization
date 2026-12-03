using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.Attempt.Billing.Contracts;
using Shop.Attempt.Platform;

namespace Shop.Attempt.Billing;

public static class BillingModule
{
    public static IServiceCollection AddBillingModule(this IServiceCollection services, string connectionString)
    {
        services.AddSingleton(new BillingDb(connectionString));
        services.AddScoped<Events>();
        services.AddScoped<BillingService>();
        services.AddScoped<IBilling>(provider => provider.GetRequiredService<BillingService>());
        return services;
    }

    public static RouteGroupBuilder MapBillingModule(this RouteGroupBuilder api)
    {
        api.MapGet("/invoices/{number}", (string number, BillingService billing) => billing.GetAsync(number));
        api.MapPost("/invoices/{number}/pay", (string number, BillingService billing) => billing.PayAsync(number));
        api.MapGet("/customers/{id}/balance", (string id, BillingService billing) => billing.BalanceAsync(id));
        return api;
    }
}
