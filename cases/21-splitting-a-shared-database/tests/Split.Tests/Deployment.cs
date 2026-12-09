using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Xunit;

// Tests stop and start services, count the commands the process sends and create roles on the servers. One at a time.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Split.Tests;

public enum Version { SharedDatabase, FirstSplit, TwoDatabases }

/// <summary>A service on a fixed address that can be stopped, started again and replaced by another release.</summary>
public sealed class Hosted(Func<string, WebApplication> build)
{
    private Func<string, WebApplication> _build = build;
    private WebApplication? _app;

    public string Url { get; } = "http://127.0.0.1:" + FreePort();
    public bool Running => _app != null;

    public async Task StartAsync()
    {
        _app = _build(Url);
        await _app.StartAsync();
    }

    public async Task StopAsync()
    {
        if (_app == null) return;
        await _app.StopAsync();
        await _app.DisposeAsync();
        _app = null;
    }

    public async Task ReplaceAsync(Func<string, WebApplication> build)
    {
        await StopAsync();
        _build = build;
        await StartAsync();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

/// <summary>
/// The two services of one version with fresh databases. Two PostgreSQL servers are used: SPLIT_PG_SHARED has
/// the shared database (and later the one of the customer service), SPLIT_PG_ORDERS the one of the order service.
/// </summary>
public sealed class Deployment : IAsyncDisposable
{
    public static readonly string SharedServer = Environment.GetEnvironmentVariable("SPLIT_PG_SHARED") ?? "Host=localhost;Port=54321;Username=postgres;Password=local_dev_only";
    public static readonly string OrdersServer = Environment.GetEnvironmentVariable("SPLIT_PG_ORDERS") ?? "Host=localhost;Port=54322;Username=postgres;Password=local_dev_only";

    /// <summary>How the second server reaches the first one (for the subscription): a libpq connection string without dbname.</summary>
    public static readonly string SharedServerFromOrdersServer = Environment.GetEnvironmentVariable("SPLIT_PG_SHARED_INTERNAL") ?? "host=pg-shared port=5432 user=postgres password=local_dev_only";

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..12];
    private readonly List<(string Server, string Database)> _databases = [];
    private static bool _rolesCreated;

    public Hosted CustomersService { get; private set; } = null!;
    public Hosted OrdersService { get; private set; } = null!;
    public HttpClient Customers { get; private set; } = null!;
    public HttpClient Orders { get; private set; } = null!;

    /// <summary>Connection strings of the owner, for what the tests look up behind the back of the services.</summary>
    public string CustomersDb { get; private set; } = null!;
    public string OrdersDb { get; set; } = null!;

    public static string As(string connectionString, string user) =>
        new NpgsqlConnectionStringBuilder(connectionString) { Username = user, Password = "local_dev_only" }.ConnectionString;

    public static async Task<Deployment> StartAsync(Version version, int pollMilliseconds = 100)
    {
        var deployment = new Deployment();
        await deployment.CreateAsync(version, pollMilliseconds);
        await deployment.CustomersService.StartAsync();
        await deployment.OrdersService.StartAsync();
        return deployment;
    }

    private async Task CreateAsync(Version version, int pollMilliseconds)
    {
        await CreateRolesAsync();
        Hosted customers = null!, orders = null!;
        switch (version)
        {
            case Version.SharedDatabase:
                CustomersDb = OrdersDb = await CreateDatabaseAsync(SharedServer, "shop", "before.sql");
                customers = new Hosted(url => global::Customers.Before.CustomersApp.Build(CustomersDb, At(url)));
                orders = new Hosted(url => global::Orders.Before.OrdersApp.Build(OrdersDb, At(url)));
                break;
            case Version.FirstSplit:
                CustomersDb = await CreateDatabaseAsync(SharedServer, "customers", "first-split-customers.sql");
                OrdersDb = await CreateDatabaseAsync(OrdersServer, "orders", "first-split-orders.sql");
                customers = new Hosted(url => global::Customers.Attempt.CustomersApp.Build(CustomersDb, orders.Url, At(url)));
                orders = new Hosted(url => global::Orders.Attempt.OrdersApp.Build(OrdersDb, customers.Url, At(url)));
                break;
            case Version.TwoDatabases:
                CustomersDb = await CreateDatabaseAsync(SharedServer, "customers", "customers.sql");
                OrdersDb = await CreateDatabaseAsync(OrdersServer, "orders", "orders.sql");
                customers = new Hosted(url => global::Customers.CustomersApp.Build(new(As(CustomersDb, "customers_svc"), orders.Url), At(url)));
                orders = new Hosted(url => global::Orders.OrdersApp.Build(new(As(OrdersDb, "orders_svc"), customers.Url, pollMilliseconds), At(url)));
                break;
        }
        Use(customers, orders);
    }

    private void Use(Hosted customers, Hosted orders)
    {
        CustomersService = customers;
        OrdersService = orders;
        Customers = Client(customers.Url);
        Orders = Client(orders.Url);
    }

    /// <summary>The shared database with the two old applications, as the starting point of the move.</summary>
    public static async Task<Deployment> StartSharedForMoveAsync()
    {
        var deployment = new Deployment();
        await CreateRolesAsync();
        var db = deployment.CustomersDb = deployment.OrdersDb = await deployment.CreateDatabaseAsync(SharedServer, "shop", "before.sql");
        deployment.Use(
            new Hosted(url => global::Customers.Before.CustomersApp.Build(db, At(url))),
            new Hosted(url => global::Orders.Before.OrdersApp.Build(db, At(url))));
        await deployment.CustomersService.StartAsync();
        await deployment.OrdersService.StartAsync();
        return deployment;
    }

    // A connection per request: a service that was restarted must not be reached through a connection of its predecessor.
    private static HttpClient Client(string url)
    {
        var client = new HttpClient { BaseAddress = new Uri(url), Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.ConnectionClose = true;
        return client;
    }

    public static Action<WebApplicationBuilder> At(string url) => builder =>
    {
        builder.WebHost.UseUrls(url);
        builder.Logging.ClearProviders();
        if (Environment.GetEnvironmentVariable("SPLIT_LOG") != null) builder.Logging.AddSimpleConsole();
    };

    private static async Task CreateRolesAsync()
    {
        if (_rolesCreated) return;
        await RunScriptAsync(SharedServer, "roles.sql");
        await RunScriptAsync(OrdersServer, "roles.sql");
        _rolesCreated = true;
    }

    public async Task<string> CreateDatabaseAsync(string server, string name, params string[] scripts)
    {
        var database = $"{name}_{_suffix}";
        await using (var admin = NpgsqlDataSource.Create(server))
            await admin.CreateCommand($"CREATE DATABASE {database}").ExecuteNonQueryAsync();
        _databases.Add((server, database));
        var connectionString = new NpgsqlConnectionStringBuilder(server) { Database = database, MaxPoolSize = 30 }.ConnectionString;
        foreach (var script in scripts) await RunScriptAsync(connectionString, script);
        return connectionString;
    }

    /// <summary>
    /// Runs a script the way psql does: one statement after the other on one connection, each in its own
    /// transaction unless the script says BEGIN. psql variables of the form :'name' are replaced.
    /// </summary>
    public static async Task RunScriptAsync(string connectionString, string file, params (string Name, string Value)[] variables)
    {
        var text = File.ReadAllText(ScriptPath(file));
        foreach (var (name, value) in variables) text = text.Replace($":'{name}'", "'" + value.Replace("'", "''") + "'");

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        var statement = new List<string>();
        var inBody = false;
        foreach (var line in text.Split('\n'))
        {
            if (statement.Count == 0 && (line.Trim().Length == 0 || line.TrimStart().StartsWith("--"))) continue;
            statement.Add(line);
            if (line.Contains("$$") && line.Split("$$").Length % 2 == 0) inBody = !inBody;
            if (inBody || !line.TrimEnd().EndsWith(';')) continue;
            await using var command = new NpgsqlCommand(string.Join('\n', statement), connection);
            await command.ExecuteNonQueryAsync();
            statement.Clear();
        }
    }

    public static string ScriptPath(string file)
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
            foreach (var candidate in new[] { Path.Combine(directory.FullName, "database", file), Path.Combine(directory.FullName, "database", "migration", file) })
                if (File.Exists(candidate)) return candidate;
        throw new FileNotFoundException(file);
    }

    public static async Task<List<T>> QueryAsync<T>(string connectionString, string sql, Func<NpgsqlDataReader, T> map)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(map(reader));
        return rows;
    }

    public static async Task<T> ScalarAsync<T>(string connectionString, string sql) => (await QueryAsync(connectionString, sql, row => row.GetFieldValue<T>(0))).Single();

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Customers?.Dispose();
        Orders?.Dispose();
        await CustomersService.StopAsync();
        await OrdersService.StopAsync();
        NpgsqlConnection.ClearAllPools();

        // A move that failed half-way leaves a subscription and its slot behind; both stand in the way of DROP DATABASE.
        foreach (var (server, database) in _databases.AsEnumerable().Reverse())
        {
            var db = new NpgsqlConnectionStringBuilder(server) { Database = database, Pooling = false }.ConnectionString;
            try { await ExecuteAsync(db, "DROP SUBSCRIPTION IF EXISTS orders_move"); } catch (NpgsqlException) { }
            try
            {
                await ExecuteAsync(db, "SELECT pg_terminate_backend(active_pid) FROM pg_replication_slots WHERE database = current_database() AND active_pid IS NOT NULL");
                await ExecuteAsync(db, "SELECT pg_drop_replication_slot(slot_name) FROM pg_replication_slots WHERE database = current_database()");
            }
            catch (NpgsqlException) { }
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(server, $"DROP DATABASE IF EXISTS {database} WITH (FORCE)");
        }
    }
}

/// <summary>Counts the SQL commands and the outgoing HTTP requests of this process, whichever version sends them.</summary>
public sealed class Counter : IDisposable
{
    private readonly ActivityListener _listener;
    private int _sql, _http;

    public Counter()
    {
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Npgsql" or "System.Net.Http",
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllData,
            ActivityStopped = activity =>
            {
                if (activity.Source.Name == "Npgsql") Interlocked.Increment(ref _sql);
                else if (activity.OperationName == "System.Net.Http.HttpRequestOut") Interlocked.Increment(ref _http);
            },
        };
        ActivitySource.AddActivityListener(_listener);
    }

    public int Sql => _sql;
    public int Http => _http;
    public void Dispose() => _listener.Dispose();
}

public record Customer(long Id, string Name, string Email, decimal CreditLimit, string Status);
public record Order(long Id, long CustomerId, string Customer, string Reference, decimal Total, string Status);
public record OrderPage(int Total, List<Order> Items);
public record TopCustomer(long CustomerId, string Customer, int Orders, decimal Revenue);
public record Refusal(string Error);

public static class Client
{
    private static int _sequence;

    public static async Task<T> ReadAsync<T>(this HttpResponseMessage response) => (await response.Content.ReadFromJsonAsync<T>())!;

    public static async Task<Customer> NewCustomerAsync(this Deployment shop, string name, decimal creditLimit = 1000m)
    {
        var response = await shop.Customers.PostAsJsonAsync("/customers", new { name, email = $"c{Interlocked.Increment(ref _sequence)}@example.com", creditLimit });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<Customer>();
    }

    public static Task<HttpResponseMessage> PlaceAsync(this Deployment shop, long customerId, decimal total, string reference = "PO-1") =>
        shop.Orders.PostAsJsonAsync("/orders", new { customerId, reference, total });

    public static async Task<Order> OrderAsync(this Deployment shop, long customerId, decimal total, string reference = "PO-1")
    {
        var response = await shop.PlaceAsync(customerId, total, reference);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadAsync<Order>();
    }

    public static async Task<Order> GetOrderAsync(this Deployment shop, long id) => (await shop.Orders.GetFromJsonAsync<Order>($"/orders/{id}"))!;

    public static async Task AssertRefusedAsync(this Task<HttpResponseMessage> request, HttpStatusCode status, string error)
    {
        var response = await request;
        Assert.Equal(status, response.StatusCode);
        Assert.Equal(error, (await response.ReadAsync<Refusal>()).Error);
    }

    /// <summary>
    /// Waits for an effect that crosses from one service to the other. With a shared database the wait is
    /// zero. Returns how long it took.
    /// </summary>
    public static async Task<TimeSpan> EventuallyAsync(Func<Task<bool>> condition, string what, int seconds = 10)
    {
        var watch = Stopwatch.StartNew();
        while (true)
        {
            if (await condition()) return watch.Elapsed;
            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(seconds), $"Not within {seconds} s: {what}");
            await Task.Delay(10);
        }
    }
}
