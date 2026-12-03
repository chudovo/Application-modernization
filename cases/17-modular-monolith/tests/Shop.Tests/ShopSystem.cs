using System.Diagnostics;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

// Every test gets its own database, and one test counts the commands sent to the server. One test at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Shop.Tests;

public enum Version { Monolith, FirstSplit, ModularMonolith }

/// <summary>One version of the shop on a fresh PostgreSQL database, reachable over HTTP. The server comes from SHOP_PG.</summary>
public sealed class ShopSystem : IAsyncDisposable
{
    public static readonly string Postgres = Environment.GetEnvironmentVariable("SHOP_PG") ?? "Host=localhost;Port=54320;Username=postgres;Password=local_dev_only";

    private readonly string _database = "shop_" + Guid.NewGuid().ToString("N");
    private WebApplication? _app;

    public HttpClient Http { get; private set; } = null!;

    /// <summary>The connection string of the test database for the given user.</summary>
    public string ConnectionString(string user, string password = "local_dev_only") =>
        new NpgsqlConnectionStringBuilder(Postgres) { Database = _database, Username = user, Password = password, MaxPoolSize = 20 }.ConnectionString;

    private string AdminConnectionString => new NpgsqlConnectionStringBuilder(Postgres) { Database = _database }.ConnectionString;

    public static async Task<ShopSystem> StartAsync(Version version)
    {
        var system = await CreateDatabaseAsync(version == Version.Monolith ? ["before.sql"] : ["roles.sql", "catalog.sql", "orders.sql", "billing.sql"]);
        await system.HostAsync(version switch
        {
            Version.Monolith => Before.ShopApp.Build(system.AdminConnectionString, Quiet),
            Version.FirstSplit => Attempt.Host.ShopApp.Build(system.ConnectionString("set per module"), Quiet),
            _ => Host.ShopApp.Build(system.ConnectionString("shop_app"), Quiet),
        });
        return system;
    }

    /// <summary>A database with only the given scripts, for hosting a single module.</summary>
    public static async Task<ShopSystem> CreateDatabaseAsync(params string[] scripts)
    {
        var system = new ShopSystem();
        await using (var server = NpgsqlDataSource.Create(Postgres))
            await server.CreateCommand($"CREATE DATABASE {system._database}").ExecuteNonQueryAsync();
        await using var admin = NpgsqlDataSource.Create(system.AdminConnectionString);
        foreach (var script in scripts) await admin.CreateCommand(Script(script)).ExecuteNonQueryAsync();
        return system;
    }

    public static void Quiet(WebApplicationBuilder builder)
    {
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        if (Environment.GetEnvironmentVariable("SHOP_LOG") != null) builder.Logging.AddSimpleConsole();
    }

    public async Task HostAsync(WebApplication app)
    {
        _app = app;
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
        Http = new HttpClient { BaseAddress = new Uri(address) };
    }

    public IServiceProvider Services => _app!.Services;

    /// <summary>Runs SQL as the owner of the database: for what the tests look up behind the application's back.</summary>
    public async Task<List<T>> AdminQueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map)
    {
        await using var admin = NpgsqlDataSource.Create(AdminConnectionString);
        await using var reader = await admin.CreateCommand(sql).ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(map(reader));
        return rows;
    }

    private static string Script(string file)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "database", file);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException(file);
    }

    public async ValueTask DisposeAsync()
    {
        Http?.Dispose();
        if (_app != null)
        {
            await _app.StopAsync();
            await _app.DisposeAsync();
        }
        NpgsqlConnection.ClearAllPools();
        await using var server = NpgsqlDataSource.Create(Postgres);
        await server.CreateCommand($"DROP DATABASE IF EXISTS {_database} WITH (FORCE)").ExecuteNonQueryAsync();
    }
}

/// <summary>Counts the commands the process sends to PostgreSQL, whichever version of the shop sends them.</summary>
public sealed class CommandCounter : IDisposable
{
    private readonly ActivityListener _listener;
    private int _count;

    public CommandCounter()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Npgsql",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = _ => Interlocked.Increment(ref _count),
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public int Count => _count;
    public void Dispose() => _listener.Dispose();
}

public record Product(string Sku, string Name, decimal Price, int Stock);
public record OrderLine(string Sku, string Name, int Quantity, decimal UnitPrice);
public record Order(long Id, string Customer, string Status, decimal Total, string Invoice, List<OrderLine> Lines);
public record Invoice(string Number, long OrderId, string Customer, decimal Amount, string Status);
public record Balance(string Customer, decimal CreditLimit, decimal Open);
public record Refusal(string Error);

public static class ShopClient
{
    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<T>())!;

    public static Task<HttpResponseMessage> OrderAsync(this HttpClient http, string customer, params (string Sku, int Quantity)[] lines) =>
        http.PostAsJsonAsync("/api/orders", new { customer, lines = lines.Select(l => new { sku = l.Sku, quantity = l.Quantity }) });

    public static async Task<int> StockAsync(this HttpClient http, string sku) => (await http.GetFromJsonAsync<Product>($"/api/products/{sku}"))!.Stock;
}
