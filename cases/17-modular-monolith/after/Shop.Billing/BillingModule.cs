using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.Billing.Contracts;

namespace Shop.Billing;

/// <summary>The only public type of the module outside its contracts: how a host switches the module on.</summary>
public static class BillingModule
{
    public static IServiceCollection AddBillingModule(this IServiceCollection services)
    {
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
