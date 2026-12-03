using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.Attempt.Catalog.Contracts;

namespace Shop.Attempt.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, string connectionString)
    {
        services.AddSingleton(new CatalogDb(connectionString));
        services.AddScoped<CatalogService>();
        services.AddScoped<ICatalog>(provider => provider.GetRequiredService<CatalogService>());
        return services;
    }

    public static RouteGroupBuilder MapCatalogModule(this RouteGroupBuilder api)
    {
        api.MapGet("/products", (CatalogService catalog) => catalog.ListAsync());
        api.MapGet("/products/{sku}", (string sku, CatalogService catalog) => catalog.GetAsync(sku));
        api.MapPost("/products", async (NewProduct product, CatalogService catalog) =>
            Results.Created($"/api/products/{product.Sku}", await catalog.AddAsync(product)));
        api.MapPut("/products/{sku}", (string sku, ProductChange change, CatalogService catalog) => catalog.ChangeAsync(sku, change));
        api.MapDelete("/products/{sku}", async (string sku, CatalogService catalog) =>
        {
            await catalog.DeleteAsync(sku);
            return Results.NoContent();
        });
        return api;
    }
}
