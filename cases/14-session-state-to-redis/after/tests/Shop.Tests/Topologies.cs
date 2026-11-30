using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Shop.Tests;

/// <summary>The shop that keeps its state in Redis. The server comes from SHOP_REDIS; every test uses its own key prefix.</summary>
public sealed class AfterShop
{
    public static readonly string Redis = Environment.GetEnvironmentVariable("SHOP_REDIS") ?? "localhost:63790";

    private readonly PriceDatabase _database = new();
    public string Prefix { get; } = $"shop-test-{Guid.NewGuid():N}:";
    public RunningShop Running { get; } = new();

    public Task<WebApplication> AddServerAsync(string? redis = null) =>
        Running.AddInstanceAsync(configure => ShopApp.Build([], configure), builder =>
        {
            builder.Services.AddSingleton(_database);
            builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Redis:Connection"] = redis ?? Redis, ["Redis:Prefix"] = Prefix });
        });

    public static async Task<AfterShop> StartAsync(int servers)
    {
        var shop = new AfterShop();
        for (var server = 0; server < servers; server++) await shop.AddServerAsync();
        return shop;
    }
}

public class On_one_server : Scenarios
{
    protected override async Task<RunningShop> StartAsync() => (await AfterShop.StartAsync(servers: 1)).Running;
}

public class On_two_servers : Scenarios
{
    protected override async Task<RunningShop> StartAsync() => (await AfterShop.StartAsync(servers: 2)).Running;
}

public class On_five_servers : Scenarios
{
    protected override async Task<RunningShop> StartAsync() => (await AfterShop.StartAsync(servers: 5)).Running;
}
