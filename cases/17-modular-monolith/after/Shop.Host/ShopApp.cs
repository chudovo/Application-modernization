using Shop.Billing;
using Shop.Catalog;
using Shop.Orders;
using Shop.Platform;

namespace Shop.Host;

/// <summary>Still one process and one deployment. The host only names the modules; it has no logic of its own.</summary>
public static class ShopApp
{
    public static WebApplication Build(string connectionString, Action<WebApplicationBuilder>? configure = null)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Services.AddShopPlatform(connectionString)
            .AddCatalogModule()
            .AddBillingModule()
            .AddOrdersModule();
        configure?.Invoke(builder);

        var app = builder.Build();
        app.MapGroup("/api").InUnitOfWork()
            .MapCatalogModule()
            .MapBillingModule()
            .MapOrdersModule();
        return app;
    }
}
