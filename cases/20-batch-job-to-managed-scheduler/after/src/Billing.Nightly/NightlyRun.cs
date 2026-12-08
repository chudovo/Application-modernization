using Npgsql;

namespace Billing;

public sealed class NightlyRun(Options options)
{
    private const decimal VatRate = 0.19m;
    private const long LockKey = 20_001;   // any number that nothing else in this database uses

    public async Task<int> RunAsync(CancellationToken stop)
    {
        // The image has no Kerberos library. Left to its default, the driver tries to load one for every new
        // connection and the runtime prints two lines of plain text into a log that is otherwise JSON.
        var settings = new NpgsqlConnectionStringBuilder(options.Database) { GssEncryptionMode = GssEncryptionMode.Disable };
        await using var connection = new NpgsqlConnection(settings.ConnectionString);
        try { await connection.OpenAsync(stop); }
        catch (NpgsqlException error) { throw new InvalidOperationException($"Cannot connect to the database on host '{settings.Host}': {error.Message}", error); }

        // One run at a time. Task Scheduler never started a second copy; a managed scheduler promises "at least once".
        // The lock belongs to this session and is gone the moment the process is, however it ends.
        if (!await ScalarAsync<bool>(connection, "SELECT pg_try_advisory_lock(@key)", stop, ("key", LockKey)))
        {
            Log.Write("info", "Another run holds the lock. Nothing to do.");
            return 0;
        }

        // Which days are due is read from the database, not from a file on the machine and not from the hour
        // at which this run happens to start.
        var today = options.Today;
        var lastDay = await ScalarAsync<DateOnly?>(connection, "SELECT MAX(day) FROM billing_runs", stop);
        for (var day = lastDay?.AddDays(1) ?? today.AddDays(-1); day < today; day = day.AddDays(1))
        {
            var created = await InvoiceDayAsync(connection, day, stop);
            var listed = await new Export(options).WriteAsync(connection, day, stop);
            await ExecuteAsync(connection, "INSERT INTO billing_runs (day, invoices) VALUES (@day, @invoices)", stop, ("day", day), ("invoices", listed));
            Log.Write("info", "Day billed.", ("day", day.ToString("yyyy-MM-dd")), ("invoices", listed), ("created_by_this_run", created));
        }
        return 0;
    }

    private async Task<int> InvoiceDayAsync(NpgsqlConnection connection, DateOnly day, CancellationToken stop)
    {
        var orders = new List<(int Id, int Customer)>();
        await using (var command = new NpgsqlCommand(
            """
            SELECT id, customer_id FROM orders
            WHERE status = 'delivered' AND invoice_id IS NULL AND delivered_at >= @from AND delivered_at < @to
            ORDER BY delivered_at, id
            """, connection))
        {
            command.Parameters.AddWithValue("from", options.StartOf(day));
            command.Parameters.AddWithValue("to", options.StartOf(day.AddDays(1)));
            await using var reader = await command.ExecuteReaderAsync(stop);
            while (await reader.ReadAsync(stop)) orders.Add((reader.GetInt32(0), reader.GetInt32(1)));
        }

        foreach (var order in orders)
        {
            // Asked to stop: stop between two orders, not in the middle of one.
            stop.ThrowIfCancellationRequested();

            // The invoice and the mark on the order are one transaction. A run that is killed here leaves
            // either both or neither.
            await using var transaction = await connection.BeginTransactionAsync(stop);

            var net = await ScalarAsync<decimal>(connection, "SELECT COALESCE(SUM(quantity * unit_price), 0) FROM order_lines WHERE order_id = @order", stop, ("order", order.Id));
            var vat = Math.Round(net * VatRate, 2, MidpointRounding.AwayFromZero);
            var next = await ScalarAsync<int>(connection, "SELECT COALESCE(MAX(CAST(substr(number, 6) AS integer)), 0) + 1 FROM invoices WHERE number LIKE @prefix", stop, ("prefix", $"{day.Year}-%"));

            var invoiceId = await ScalarAsync<int>(connection,
                """
                INSERT INTO invoices (number, order_id, customer_id, invoice_day, net, vat, gross)
                VALUES (@number, @order, @customer, @day, @net, @vat, @gross) RETURNING id
                """, stop,
                ("number", $"{day.Year}-{next:000000}"), ("order", order.Id), ("customer", order.Customer), ("day", day), ("net", net), ("vat", vat), ("gross", net + vat));

            await Task.Delay(options.OrderDelayMs, CancellationToken.None);

            await ExecuteAsync(connection, "UPDATE orders SET invoice_id = @invoice WHERE id = @order", stop, ("invoice", invoiceId), ("order", order.Id));
            await transaction.CommitAsync(CancellationToken.None);
        }
        return orders.Count;
    }

    internal static async Task<T> ScalarAsync<T>(NpgsqlConnection connection, string sql, CancellationToken stop, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        var result = await command.ExecuteScalarAsync(stop);
        return result is null or DBNull ? default! : (T)result;
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql, CancellationToken stop, params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync(stop);
    }
}
