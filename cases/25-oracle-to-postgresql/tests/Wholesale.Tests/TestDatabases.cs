using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace Wholesale.Tests;

public enum Engine { Oracle, PostgresMechanical, Postgres }

/// <summary>
/// A fresh Oracle schema with the legacy tables, procedures and data and, for the PostgreSQL engines, a fresh
/// PostgreSQL database that the data was copied into. The servers come from WHOLESALE_ORACLE (a user that may create
/// users) and WHOLESALE_PG.
/// </summary>
public sealed class TestDatabases : IAsyncDisposable
{
    private static readonly string OracleAdmin = Environment.GetEnvironmentVariable("WHOLESALE_ORACLE") ?? "User Id=system;Password=Local_dev_only_1;Data Source=localhost:15210/FREEPDB1";
    private static readonly string PostgresAdmin = Environment.GetEnvironmentVariable("WHOLESALE_PG") ?? "Host=localhost;Port=54325;Username=postgres;Password=local_dev_only";

    private readonly string _name = "w_" + Guid.NewGuid().ToString("N")[..20];
    public Database Source { get; private set; } = null!;
    public Database? Target { get; private set; }
    public IOrderDesk Store { get; private set; } = null!;
    public DataCopy? Copy { get; private set; }

    public static async Task<TestDatabases> CreateAsync(Engine engine, Func<IOrderDesk, Task>? beforeCopy = null)
    {
        var databases = new TestDatabases();
        var name = databases._name;

        // In Oracle a schema is a user. Each test gets its own and drops it afterwards.
        var admin = Database.Oracle(new OracleConnectionStringBuilder(OracleAdmin) { Pooling = false }.ConnectionString);
        await using (var connection = await admin.OpenAsync())
        {
            await connection.Command($"CREATE USER {name} IDENTIFIED BY \"Test_only_{name}\" DEFAULT TABLESPACE users QUOTA UNLIMITED ON users").RunAsync();
            await connection.Command($"GRANT CREATE SESSION, CREATE TABLE, CREATE SEQUENCE, CREATE PROCEDURE TO {name}").RunAsync();
        }
        databases.Source = Database.Oracle(new OracleConnectionStringBuilder(OracleAdmin) { UserID = name, Password = $"Test_only_{name}", Pooling = false }.ConnectionString);
        await using (var connection = await databases.Source.OpenAsync())
            foreach (var statement in OracleStatements("oracle/schema.sql").Concat(OracleStatements("oracle/data.sql")))
                await connection.Command(statement).RunAsync();

        if (engine == Engine.Oracle)
        {
            databases.Store = new OracleStore(databases.Source);
            return databases;
        }

        if (beforeCopy != null) await beforeCopy(new OracleStore(databases.Source));

        await using (var postgres = NpgsqlDataSource.Create(PostgresAdmin))
            await postgres.CreateCommand($"CREATE DATABASE {name}").ExecuteNonQueryAsync();
        databases.Target = Database.Postgres(new NpgsqlConnectionStringBuilder(PostgresAdmin) { Database = name, MaxPoolSize = 5 }.ConnectionString);
        var finished = engine == Engine.Postgres;
        await using (var connection = await databases.Target.OpenAsync())
            await connection.Command(Sql(finished ? "postgres/schema.sql" : "postgres/schema.mechanical.sql")).RunAsync();
        databases.Copy = new DataCopy(databases.Source, databases.Target);
        await databases.Copy.RunAsync();
        databases.Store = finished ? new PostgresStore(databases.Target) : new MechanicalPostgresStore(databases.Target);
        return databases;
    }

    /// <summary>Statements end with a line that holds a single slash, as in SQL*Plus. Comment lines before a statement are dropped.</summary>
    private static IEnumerable<string> OracleStatements(string file) =>
        Sql(file).ReplaceLineEndings("\n").Split("\n/\n", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => string.Join('\n', s.Split('\n').SkipWhile(line => line.StartsWith("--") || line.Trim().Length == 0)))
            .Where(s => s.Length > 0);

    private static string Sql(string file)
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
        var admin = Database.Oracle(new OracleConnectionStringBuilder(OracleAdmin) { Pooling = false }.ConnectionString);
        await using (var connection = await admin.OpenAsync())
            await connection.Command($"DROP USER {_name} CASCADE").RunAsync();
        if (Target is null) return;
        NpgsqlConnection.ClearAllPools();
        await using var postgres = NpgsqlDataSource.Create(PostgresAdmin);
        await postgres.CreateCommand($"DROP DATABASE IF EXISTS {_name} WITH (FORCE)").ExecuteNonQueryAsync();
    }
}
