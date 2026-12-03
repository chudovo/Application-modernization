using Shop.Attempt.Billing;
using Shop.Attempt.Catalog;
using Shop.Attempt.Orders;
using Shop.Attempt.Platform;

namespace Shop.Attempt.Host;

/// <summary>
/// The first version with modules: a project and a schema for each, a database login for each, contracts between
/// them. Every module opens and commits its own transactions.
/// </summary>
public static class ShopApp
{
    public static WebApplication Build(string connectionString, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services
            .AddCatalogModule(connectionString)
            .AddBillingModule(connectionString)
            .AddOrdersModule(connectionString);
        configure?.Invoke(builder);

        var app = builder.Build();
        app.MapGroup("/api").WithRefusals()
            .MapCatalogModule()
            .MapBillingModule()
            .MapOrdersModule();
        return app;
    }
}
