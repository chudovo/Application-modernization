using Npgsql;

namespace Shop.Attempt.Platform;

/// <summary>
/// The database of one module: its own login, its own connection pool, its own transactions.
/// Nothing connects the transaction of one module with the transaction of another.
/// </summary>
public class ModuleDb(string connectionString, string role)
{
    private readonly NpgsqlDataSource _pool = NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(connectionString) { Username = role }.ConnectionString);

    public async Task<Work> BeginAsync()
    {
        var connection = await _pool.OpenConnectionAsync();
        return new Work(connection, await connection.BeginTransactionAsync());
    }

    /// <summary>A single statement outside a transaction.</summary>
    public async Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, params object?[] args)
    {
        await using var connection = await _pool.OpenConnectionAsync();
        return await Work.QueryAsync(connection, null, sql, map, args);
    }
}

public sealed class Work(NpgsqlConnection connection, NpgsqlTransaction transaction) : IAsyncDisposable
{
    private static NpgsqlCommand Command(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, object?[] args)
    {
        var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var arg in args) command.Parameters.Add(new NpgsqlParameter { Value = arg ?? DBNull.Value });
        return command;
    }

    internal static async Task<List<T>> QueryAsync<T>(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, Func<NpgsqlDataReader, T> map, object?[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(map(reader));
        return rows;
    }

    public Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, params object?[] args) => QueryAsync(connection, transaction, sql, map, args);

    public async Task<int> ExecuteAsync(string sql, params object?[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        return await command.ExecuteNonQueryAsync();
    }

    public async Task<object?> ScalarAsync(string sql, params object?[] args)
    {
        await using var command = Command(connection, transaction, sql, args);
        var value = await command.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }

    public Task CommitAsync() => transaction.CommitAsync();

    /// <summary>Work that was not committed is rolled back.</summary>
    public async ValueTask DisposeAsync()
    {
        await transaction.DisposeAsync();
        await connection.DisposeAsync();
    }
}
