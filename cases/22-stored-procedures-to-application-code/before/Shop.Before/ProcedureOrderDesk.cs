using System.Data;
using Microsoft.Data.SqlClient;

namespace Shop.Before;

/// <summary>
/// The old data access layer: every method is one call of a stored procedure. Prices, discounts, tax, stock,
/// the credit limit and the order number are decided in T-SQL (database/procedures.sql).
/// </summary>
public sealed class ProcedureOrderDesk(string connectionString) : IOrderDesk
{
    private long _roundTrips;
    public long RoundTrips => Interlocked.Read(ref _roundTrips);

    public async Task<PlaceResult> PlaceAsync(int customerId, string? reference, IReadOnlyList<LineRequest> lines)
    {
        var table = new DataTable();
        table.Columns.Add("LineNumber", typeof(int));
        table.Columns.Add("Sku", typeof(string));
        table.Columns.Add("Quantity", typeof(int));
        for (var i = 0; i < lines.Count; i++) table.Rows.Add(i + 1, lines[i].Sku, lines[i].Quantity);

        await using var connection = await OpenAsync();
        await using var command = Procedure(connection, "dbo.usp_PlaceOrder");
        command.Parameters.AddWithValue("@CustomerId", customerId);
        command.Parameters.AddWithValue("@Reference", (object?)reference ?? DBNull.Value);
        command.Parameters.Add(new SqlParameter("@Lines", SqlDbType.Structured) { TypeName = "dbo.OrderLineList", Value = table });
        var orderId = command.Parameters.Add(new SqlParameter("@OrderId", SqlDbType.Int) { Direction = ParameterDirection.Output });
        var code = ReturnValue(command);

        await command.ExecuteNonQueryAsync();
        return new PlaceResult((int)code.Value, orderId.Value is int id ? id : 0);
    }

    public async Task<Order?> GetAsync(int orderId)
    {
        await using var connection = await OpenAsync();
        await using var command = Procedure(connection, "dbo.usp_GetOrder");
        command.Parameters.AddWithValue("@OrderId", orderId);
        await using var reader = await command.ExecuteReaderAsync();
        if (!await reader.ReadAsync()) return null;

        var head = (Id: reader.GetInt32(0), Number: reader.GetString(1), CustomerId: reader.GetInt32(2),
                    Reference: reader.IsDBNull(3) ? null : reader.GetString(3), Status: reader.GetString(4),
                    Net: reader.GetDecimal(5), Tax: reader.GetDecimal(6), Total: reader.GetDecimal(7), CreatedAt: reader.GetDateTime(8));
        await reader.NextResultAsync();
        var lines = new List<OrderLine>();
        while (await reader.ReadAsync())
            lines.Add(new OrderLine(reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2), reader.GetDecimal(3),
                                    reader.GetDecimal(4), reader.GetDecimal(5), reader.GetDecimal(6)));
        return new Order(head.Id, head.Number, head.CustomerId, head.Reference, head.Status, head.Net, head.Tax, head.Total, head.CreatedAt, lines);
    }

    public Task<int> CancelAsync(int orderId) => ReturnCodeAsync("dbo.usp_CancelOrder", new SqlParameter("@OrderId", orderId));

    public Task<int> CancelStaleAsync(int days) => ReturnCodeAsync("dbo.usp_CancelStaleOrders", new SqlParameter("@Days", days));

    public async Task<IReadOnlyList<SalesDay>> SalesByDayAsync(DateOnly from, DateOnly to)
    {
        await using var connection = await OpenAsync();
        await using var command = Procedure(connection, "dbo.usp_SalesByDay");
        command.Parameters.AddWithValue("@From", from.ToDateTime(TimeOnly.MinValue));
        command.Parameters.AddWithValue("@To", to.ToDateTime(TimeOnly.MinValue));
        await using var reader = await command.ExecuteReaderAsync();
        var days = new List<SalesDay>();
        while (await reader.ReadAsync())
            days.Add(new SalesDay(DateOnly.FromDateTime(reader.GetDateTime(0)), reader.GetInt32(1), reader.GetDecimal(2), reader.GetInt32(3)));
        return days;
    }

    private async Task<int> ReturnCodeAsync(string procedure, SqlParameter parameter)
    {
        await using var connection = await OpenAsync();
        await using var command = Procedure(connection, procedure);
        command.Parameters.Add(parameter);
        var code = ReturnValue(command);
        await command.ExecuteNonQueryAsync();
        return (int)code.Value;
    }

    private async Task<SqlConnection> OpenAsync()
    {
        var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        return connection;
    }

    private SqlCommand Procedure(SqlConnection connection, string name)
    {
        Interlocked.Increment(ref _roundTrips);
        return new SqlCommand(name, connection) { CommandType = CommandType.StoredProcedure };
    }

    private static SqlParameter ReturnValue(SqlCommand command) =>
        command.Parameters.Add(new SqlParameter("@ReturnValue", SqlDbType.Int) { Direction = ParameterDirection.ReturnValue });
}
