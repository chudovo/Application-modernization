using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Shop.Tests;

public static class BeforeShop
{
    /// <summary>
    /// Starts the unchanged shop on a number of servers. Each server has its own memory and its own disk; they share
    /// the database with the prices.
    /// </summary>
    public static async Task<RunningShop> StartAsync(int servers, bool sharedKeys = false)
    {
        var shop = new RunningShop();
        var database = new PriceDatabase();
        var sharedHome = Directory.CreateTempSubdirectory("shop-shared-");
        for (var server = 0; server < servers; server++)
        {
            // On its own machine each instance keeps its cookie encryption keys in its own home directory.
            var home = sharedKeys ? sharedHome : Directory.CreateTempSubdirectory("shop-server-");
            await shop.AddInstanceAsync(configure => ShopApp.Build([], configure), builder =>
            {
                builder.Services.AddSingleton(database);
                builder.Services.AddDataProtection().PersistKeysToFileSystem(home);
            });
        }
        return shop;
    }
}

public class On_one_server : Scenarios
{
    protected override Task<RunningShop> StartAsync() => BeforeShop.StartAsync(servers: 1);
}

// Not a goal: the same shop simply started twice behind a load balancer, to see what that does.
[Trait("Kind", "Attempt")]
public class On_two_servers_as_it_is : Scenarios
{
    protected override Task<RunningShop> StartAsync() => BeforeShop.StartAsync(servers: 2);
}

// Also not a goal: the same, with the cookie encryption keys on a shared folder, so that signing in works.
[Trait("Kind", "Attempt")]
public class On_two_servers_with_shared_keys : Scenarios
{
    protected override Task<RunningShop> StartAsync() => BeforeShop.StartAsync(servers: 2, sharedKeys: true);
}
