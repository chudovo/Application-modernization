using Npgsql;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]   // the measurements read server-wide counters

namespace EventLog.Tests;

/// <summary>The states the database passes through on the way from one table to a partitioned one.</summary>
public enum Schema { Before = 0, Expanded = 1, Building = 3, Swapped = 4, Contracted = 5 }

/// <summary>
/// A fresh PostgreSQL database with the old table and its rows, which can be moved forward step by step.
/// The server comes from the EVENTLOG_PG environment variable.
/// </summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private static readonly string Server = Environment.GetEnvironmentVariable("EVENTLOG_PG")
        ?? "Host=localhost;Port=54320;Username=postgres;Password=local_dev_only";

    /// <summary>The tests run as of December 2026: partitions exist up to the month after.</summary>
    public static readonly DateTime LastMonth = Partitions.Month(2027, 1);

    public static readonly string[] NotesSteps = ["steps/2a-notes-reference.sql", "steps/2b-notes-validate.sql", "steps/2c-notes-drop-old-reference.sql"];

    private readonly string _name = "eventlog_" + Guid.NewGuid().ToString("N");
    public NpgsqlDataSource Db { get; private set; } = null!;
    public Schema State { get; private set; } = Schema.Before;
    public bool IsFirstAttempt { get; private set; }

    public static async Task<TestDatabase> CreateAsync(Schema state = Schema.Before)
    {
        var database = await EmptyAsync();
        await database.ExecuteAsync(Sql("before.sql"));
        await database.ExecuteAsync(Sql("seed.sql"));
        await database.AdvanceToAsync(state);
        return database;
    }

    public static async Task<TestDatabase> FirstAttemptAsync()
    {
        var database = await EmptyAsync();
        database.IsFirstAttempt = true;
        await database.ExecuteAsync(Sql("first-attempt.sql"));
        await database.ExecuteAsync(Sql("seed.sql"));
        return database;
    }

    private static async Task<TestDatabase> EmptyAsync()
    {
        var database = new TestDatabase();
        await using (var admin = NpgsqlDataSource.Create(Server))
            await admin.CreateCommand($"CREATE DATABASE {database._name}").ExecuteNonQueryAsync();
        database.Db = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(Server)
            { Database = database._name, MaxPoolSize = 40, Timezone = "UTC", CommandTimeout = 300 }.ConnectionString);
        return database;
    }

    /// <summary>Applies the steps between the current state and the target, the copies included.</summary>
    public async Task AdvanceToAsync(Schema target, int batchSize = 5_000)
    {
        var migrator = new Migrator(Db);
        var backfill = new Backfill(Db);
        var lockTimeout = TimeSpan.FromSeconds(2);
        if (State < Schema.Expanded && target >= Schema.Expanded)
        {
            await migrator.RunAsync(Sql("steps/1-expand.sql"), lockTimeout);
            await backfill.RefsAsync(batchSize);
            Assert.Equal(0, await backfill.RefDifferencesAsync());
            foreach (var step in NotesSteps) await migrator.RunAsync(Sql(step), lockTimeout);
        }
        if (State < Schema.Building && target >= Schema.Building)
        {
            await migrator.RunAsync(Sql("steps/3a-build.sql"), lockTimeout);
            var oldest = await ScalarAsync<DateTime>("SELECT COALESCE(date_trunc('month', min(occurred_at) AT TIME ZONE 'UTC'), '2026-12-01') FROM events");
            await Partitions.EnsureMonthsAsync(Db, DateTime.SpecifyKind(oldest, DateTimeKind.Utc), LastMonth, lockTimeout, parent: "events_new");
            await migrator.RunAsync(Sql("steps/3b-mirror.sql"), lockTimeout);
            await backfill.RowsAsync(batchSize);
            Assert.Equal(0, await backfill.DifferencesAsync());
        }
        if (State < Schema.Swapped && target >= Schema.Swapped) await migrator.RunAsync(Sql("steps/4-swap.sql"), lockTimeout);
        if (State < Schema.Contracted && target >= Schema.Contracted) await migrator.RunAsync(Sql("steps/5-contract.sql"), lockTimeout);
        State = target;
    }

    public IEventLog Before => new HeapEventLog(Db);
    public IEventLog After => new PartitionedEventLog(Db);
    public IEventLog FirstAttempt => new FirstAttemptEventLog(Db);

    public async Task<T> ScalarAsync<T>(string sql) => (T)(await Db.CreateCommand(sql).ExecuteScalarAsync())!;

    public async Task ExecuteAsync(string sql)
    {
        await using var command = Db.CreateCommand(sql);
        command.CommandTimeout = 600;
        await command.ExecuteNonQueryAsync();
    }

    public async Task<string> ErrorOfAsync(string sql)
    {
        try { await ExecuteAsync(sql); }
        catch (PostgresException e) { return e.MessageText; }
        return "(no error)";
    }

    public static string Sql(string file)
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
        await Db.DisposeAsync();
        await using var admin = NpgsqlDataSource.Create(Server);
        await admin.CreateCommand($"DROP DATABASE IF EXISTS {_name} WITH (FORCE)").ExecuteNonQueryAsync();
    }
}
