using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Shop.Catalog.Contracts;

namespace Shop.Catalog;

/// <summary>The only public type of the module outside its contracts: how a host switches the module on.</summary>
public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services)
    {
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
