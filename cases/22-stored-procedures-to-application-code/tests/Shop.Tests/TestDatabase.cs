using System.Collections.Concurrent;
using Microsoft.Data.SqlClient;
using Shop.Attempt;
using Shop.Before;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Shop.Tests;

public enum Version { Procedures, FirstPort, Code }

/// <summary>
/// A database on the test server, built from the scripts in /database. The administrator connection is used to
/// prepare data and to look at the tables. The order desks connect as shop_app, the login of the application.
/// </summary>
public sealed class TestDatabase
{
    private static readonly string Server =
        Environment.GetEnvironmentVariable("SHOP_SQLSERVER") ?? "Server=localhost,1433;User Id=sa;Password=Local_dev_only_1;TrustServerCertificate=True";
    private static readonly ConcurrentDictionary<Version, Task<TestDatabase>> Shared = new();
    private static int _nextId = 1000;

    public string Name { get; }
    public string Admin { get; }
    public string App { get; }

    private TestDatabase(string name)
    {
        Name = name;
        Admin = new SqlConnectionStringBuilder(Server) { InitialCatalog = name }.ConnectionString;
        App = new SqlConnectionStringBuilder(Server) { InitialCatalog = name, UserID = "shop_app", Password = "Shop_app_local_1" }.ConnectionString;
    }

    /// <summary>One database per version for the contract, created on first use.</summary>
    public static Task<TestDatabase> ForAsync(Version version) => Shared.GetOrAdd(version, v => v switch
    {
        Version.Procedures => CreateAsync("Shop_procedures", "schema.sql", "procedures.sql"),
        // The first port and the finished version run on a database that has no procedure in it.
        Version.FirstPort => CreateAsync("Shop_first_port", "schema.sql", "migration/01-grant-table-rights.sql"),
        _ => CreateAsync("Shop_code", "schema.sql", "migration/01-grant-table-rights.sql"),
    });

    public static async Task<TestDatabase> CreateAsync(string name, params string[] scripts)
    {
        await using (var server = new SqlConnection(Server))
        {
            await server.OpenAsync();
            await ExecuteAsync(server, $"""
                IF DB_ID('{name}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{name}];
                END
                CREATE DATABASE [{name}];
                """);
        }
        var database = new TestDatabase(name);
        foreach (var script in scripts) await database.RunScriptAsync(script);
        return database;
    }

    public IOrderDesk Desk(Version version) => version switch
    {
        Version.Procedures => new ProcedureOrderDesk(App),
        Version.FirstPort => new FirstPortOrderDesk(App),
        _ => new CodeOrderDesk(App),
    };

    /// <summary>Runs a script from /database the way sqlcmd does: batch by batch, split at GO.</summary>
    public async Task RunScriptAsync(string script)
    {
        var text = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "database", script));
        await using var connection = new SqlConnection(Admin);
        await connection.OpenAsync();
        foreach (var batch in System.Text.RegularExpressions.Regex.Split(text, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline))
            if (!string.IsNullOrWhiteSpace(batch)) await ExecuteAsync(connection, batch);
    }

    public async Task<int> ExecuteAsync(string sql, params object?[] args)
    {
        await using var connection = new SqlConnection(Admin);
        await connection.OpenAsync();
        return await ExecuteAsync(connection, sql, args);
    }

    public Task<T> ScalarAsync<T>(string sql, params object?[] args) => ScalarOnAsync<T>(Admin, sql, args);

    public static async Task<T> ScalarOnAsync<T>(string connectionString, string sql, params object?[] args)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = Command(connection, sql, args);
        var value = await command.ExecuteScalarAsync();
        return value is null or DBNull ? default! : (T)value;
    }

    public async Task<List<object?[]>> RowsAsync(string sql, params object?[] args)
    {
        await using var connection = new SqlConnection(Admin);
        await connection.OpenAsync();
        await using var command = Command(connection, sql, args);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<object?[]>();
        while (await reader.ReadAsync())
        {
            var row = new object?[reader.FieldCount];
            reader.GetValues(row!);
            rows.Add(row);
        }
        return rows;
    }

    // ---- test data ----

    public async Task<int> NewCustomerAsync(string country = "DE", decimal creditLimit = 1_000_000m, decimal? discount = null, string status = "active")
    {
        var id = Interlocked.Increment(ref _nextId);
        await ExecuteAsync("INSERT INTO dbo.Customers (Id, Name, Country, Status, CreditLimit, DiscountPercent) VALUES (@p0, @p1, @p2, @p3, @p4, @p5)",
            id, $"Customer {id}", country, status, creditLimit, discount);
        return id;
    }

    public async Task<string> NewProductAsync(decimal price, decimal taxPercent = 19m, int stock = 1000)
    {
        var sku = $"P-{Interlocked.Increment(ref _nextId)}";
        await ExecuteAsync("INSERT INTO dbo.Products (Sku, Name, UnitPrice, TaxPercent, Stock) VALUES (@p0, @p1, @p2, @p3, @p4)",
            sku, $"Product {sku}", price, taxPercent, stock);
        return sku;
    }

    public Task<int> StockAsync(string sku) => ScalarAsync<int>("SELECT Stock FROM dbo.Products WHERE Sku = @p0", sku);
    public Task<int> OrderCountAsync(int customerId) => ScalarAsync<int>("SELECT COUNT(*) FROM dbo.Orders WHERE CustomerId = @p0", customerId);

    private static async Task<int> ExecuteAsync(SqlConnection connection, string sql, params object?[] args)
    {
        await using var command = Command(connection, sql, args);
        return await command.ExecuteNonQueryAsync();
    }

    private static SqlCommand Command(SqlConnection connection, string sql, object?[] args)
    {
        var command = new SqlCommand(sql, connection) { CommandTimeout = 120 };
        for (var i = 0; i < args.Length; i++) command.Parameters.AddWithValue($"@p{i}", args[i] ?? DBNull.Value);
        return command;
    }
}
