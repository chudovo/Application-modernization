using System.Globalization;
using Npgsql;

namespace Billing;

/// <summary>The file accounting collects every morning. One per day, also when the day had no deliveries.</summary>
public sealed class Export(Options options)
{
    public async Task<int> WriteAsync(NpgsqlConnection connection, DateOnly day, CancellationToken stop)
    {
        // The file lists what the database holds for the day, not what this run created. A run that carries on
        // after an interrupted one writes the same complete file.
        var lines = new List<string> { "number;order;customer;net;vat;gross" };
        await using (var command = new NpgsqlCommand(
            """
            SELECT i.number, i.order_id, c.name, i.net, i.vat, i.gross
            FROM invoices i JOIN customers c ON c.id = i.customer_id
            WHERE i.invoice_day = @day ORDER BY i.number
            """, connection))
        {
            command.Parameters.AddWithValue("day", day);
            await using var reader = await command.ExecuteReaderAsync(stop);
            while (await reader.ReadAsync(stop))
                lines.Add(string.Join(";", reader.GetString(0), reader.GetInt32(1), reader.GetString(2),
                    Money(reader.GetDecimal(3)), Money(reader.GetDecimal(4)), Money(reader.GetDecimal(5))));
        }

        // Written under another name and renamed: whoever collects the folder never sees half a file.
        Directory.CreateDirectory(options.ExportFolder);
        var path = Path.Combine(options.ExportFolder, $"invoices-{day:yyyy-MM-dd}.csv");
        var temporary = path + ".tmp";
        await File.WriteAllTextAsync(temporary, string.Join("\r\n", lines) + "\r\n", stop);
        File.Move(temporary, path, overwrite: true);
        return lines.Count - 1;
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
}
