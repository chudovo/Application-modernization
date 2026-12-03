using Npgsql;

namespace Shop.Platform;

/// <summary>
/// One connection and one transaction for one request, shared by every module that takes part in it.
/// A module never sees the connection. It gets a <see cref="ModuleDb"/>, and every statement sent through it
/// runs under the database role of that module.
/// </summary>
public sealed class UnitOfWork(NpgsqlDataSource pool) : IAsyncDisposable
{
    private NpgsqlConnection? _connection;
    private NpgsqlTransaction? _transaction;
    private string? _role;

    /// <summary>
    /// The database as the module that owns <typeparamref name="TMarker"/> may see it. The module is taken from
    /// the assembly of the type: Shop.Orders becomes the role orders_module. Each module passes an internal type
    /// of its own, and the compiler does not let another module name it.
    /// </summary>
    public ModuleDb For<TMarker>() => new(this, typeof(TMarker).Assembly.GetName().Name!.Split('.')[^1].ToLowerInvariant() + "_module");

    internal async Task<NpgsqlBatch> BatchAsync(string role, string sql, object?[] args)
    {
        if (_connection == null)
        {
            _connection = await pool.OpenConnectionAsync();
            _transaction = await _connection.BeginTransactionAsync();
        }

        var batch = new NpgsqlBatch(_connection, _transaction);
        if (_role != role)
        {
            // LOCAL: the role lasts until the end of the transaction and never leaks into the connection pool.
            // It travels in the same round trip as the statement.
            batch.BatchCommands.Add(new NpgsqlBatchCommand($"SET LOCAL ROLE {role}"));
            _role = role;
        }

        var command = new NpgsqlBatchCommand(sql);
        foreach (var arg in args) command.Parameters.Add(new NpgsqlParameter { Value = arg ?? DBNull.Value });
        batch.BatchCommands.Add(command);
        return batch;
    }

    public async Task CommitAsync()
    {
        if (_transaction != null) await _transaction.CommitAsync();
        await ReleaseAsync();
    }

    public async Task RollbackAsync()
    {
        if (_transaction != null) await _transaction.RollbackAsync();
        await ReleaseAsync();
    }

    private async Task ReleaseAsync()
    {
        if (_transaction != null) await _transaction.DisposeAsync();
        if (_connection != null) await _connection.DisposeAsync();
        (_connection, _transaction, _role) = (null, null, null);
    }

    /// <summary>Work that nobody committed is rolled back.</summary>
    public async ValueTask DisposeAsync() => await ReleaseAsync();
}

/// <summary>The part of the database one module may use, inside the transaction of the current request.</summary>
public sealed class ModuleDb
{
    private readonly UnitOfWork _work;
    private readonly string _role;

    internal ModuleDb(UnitOfWork work, string role) => (_work, _role) = (work, role);

    public async Task<int> ExecuteAsync(string sql, params object?[] args)
    {
        await using var batch = await _work.BatchAsync(_role, sql, args);
        return await batch.ExecuteNonQueryAsync();
    }

    public async Task<object?> ScalarAsync(string sql, params object?[] args)
    {
        await using var batch = await _work.BatchAsync(_role, sql, args);
        var value = await batch.ExecuteScalarAsync();
        return value is DBNull ? null : value;
    }

    public async Task<List<T>> QueryAsync<T>(string sql, Func<NpgsqlDataReader, T> map, params object?[] args)
    {
        await using var batch = await _work.BatchAsync(_role, sql, args);
        await using var reader = await batch.ExecuteReaderAsync();
        var rows = new List<T>();
        while (await reader.ReadAsync()) rows.Add(map(reader));
        return rows;
    }
}
