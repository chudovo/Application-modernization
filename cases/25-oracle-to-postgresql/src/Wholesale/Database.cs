using System.Data.Common;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace Wholesale;

/// <summary>A database to connect to, and the few lines of ADO.NET that all three stores share.</summary>
public sealed record Database(DbProviderFactory Factory, string ConnectionString)
{
    public static Database Oracle(string connectionString) => new(OracleClientFactory.Instance, connectionString);
    public static Database Postgres(string connectionString) => new(NpgsqlFactory.Instance, connectionString);

    public async Task<DbConnection> OpenAsync()
    {
        var connection = Factory.CreateConnection()!;
        connection.ConnectionString = ConnectionString;
        await connection.OpenAsync();
        return connection;
    }

    public async Task<T> WithConnectionAsync<T>(Func<DbConnection, Task<T>> work)
    {
        await using var connection = await OpenAsync();
        return await work(connection);
    }
}

public static class Commands
{
    /// <summary>A command with named parameters. The names are written :name for Oracle and @name for PostgreSQL in the SQL text.</summary>
    public static DbCommand Command(this DbConnection connection, string sql, params (string Name, object? Value)[] parameters)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        if (command is OracleCommand oracle) oracle.BindByName = true;
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value ?? DBNull.Value;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    public static DbCommand In(this DbCommand command, DbTransaction transaction)
    {
        command.Transaction = transaction;
        return command;
    }

    public static async Task<object?> ScalarAsync(this DbCommand command)
    {
        await using (command)
        {
            var value = await command.ExecuteScalarAsync();
            return value is DBNull ? null : value;
        }
    }

    public static async Task<int> RunAsync(this DbCommand command)
    {
        await using (command) return await command.ExecuteNonQueryAsync();
    }

    public static async Task<List<T>> ListAsync<T>(this DbCommand command, Func<DbDataReader, T> read)
    {
        await using (command)
        await using (var reader = await command.ExecuteReaderAsync())
        {
            var rows = new List<T>();
            while (await reader.ReadAsync()) rows.Add(read(reader));
            return rows;
        }
    }

    public static string? Text(this DbDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetString(i);
    public static DateTime? Date(this DbDataReader reader, int i) => reader.IsDBNull(i) ? null : reader.GetDateTime(i);
}
