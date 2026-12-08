using System.Diagnostics;
using System.Globalization;
using Npgsql;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Billing.Tests;

/// <summary>Moments as the people in the business say them: wall-clock time in Germany.</summary>
public static class Berlin
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Berlin");

    public static DateTimeOffset At(string local)
    {
        var time = DateTime.ParseExact(local, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        return new DateTimeOffset(time, Zone.GetUtcOffset(time));
    }
}

public sealed record InvoiceRow(string Number, int OrderId, string Day, decimal Net, decimal Vat, decimal Gross);

/// <summary>The database as the shop sees it: customers, orders, lines, invoices. Nothing here knows which version of the job runs.</summary>
public static class Db
{
    public static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("BILLING_DB") ?? "Host=localhost;Database=billing;Username=billing;Password=billing";

    private static readonly string CaseRoot = FindCaseRoot();

    private static string FindCaseRoot()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !File.Exists(Path.Combine(folder.FullName, "db", "schema.sql"))) folder = folder.Parent;
        return folder?.FullName ?? throw new InvalidOperationException("db/schema.sql not found above the test folder.");
    }

    /// <summary>
    /// An empty database with the old tables. BILLING_MIGRATION names the script a version brings along
    /// (after/db/migrate.sql); it is applied the way it would be at cutover, on top of the old tables.
    /// </summary>
    public static void Reset()
    {
        Execute("DROP SCHEMA public CASCADE; CREATE SCHEMA public;");
        Execute(File.ReadAllText(Path.Combine(CaseRoot, "db", "schema.sql")));
        if (Environment.GetEnvironmentVariable("BILLING_MIGRATION") is { Length: > 0 } migration)
            Execute(File.ReadAllText(Path.Combine(CaseRoot, migration)));
        Execute("INSERT INTO customers (id, name) VALUES (1, 'Müller & Söhne GmbH'), (2, 'Nordwind AG'), (3, 'Bäckerei Krause')");
    }

    public static void Execute(string sql, params (string Name, object Value)[] parameters)
    {
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        command.ExecuteNonQuery();
    }

    public static T Scalar<T>(string sql)
    {
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        return (T)command.ExecuteScalar()!;
    }

    /// <summary>A delivered order with one line of the given net amount, unless lines are given.</summary>
    public static void Delivered(int id, string deliveredBerlin, int customer = 1, decimal net = 100m, params (string Sku, int Quantity, decimal Price)[] lines) =>
        Order(id, "delivered", Berlin.At(deliveredBerlin), customer, lines.Length > 0 ? lines : [("A-100", 1, net)]);

    public static void Order(int id, string status, DateTimeOffset? delivered, int customer = 1, params (string Sku, int Quantity, decimal Price)[] lines)
    {
        Execute("INSERT INTO orders (id, customer_id, status, delivered_at) VALUES (@id, @customer, @status, @delivered)",
            ("id", id), ("customer", customer), ("status", status), ("delivered", delivered is null ? DBNull.Value : delivered.Value.UtcDateTime));
        if (lines.Length == 0) lines = [("A-100", 1, 100m)];
        for (var position = 0; position < lines.Length; position++)
            Execute("INSERT INTO order_lines (order_id, position, sku, quantity, unit_price) VALUES (@order, @position, @sku, @quantity, @price)",
                ("order", id), ("position", position + 1), ("sku", lines[position].Sku), ("quantity", lines[position].Quantity), ("price", lines[position].Price));
    }

    /// <summary>An order that was billed in the past, by hand or by an earlier run.</summary>
    public static void AlreadyBilled(int id, string deliveredBerlin, string number)
    {
        Delivered(id, deliveredBerlin);
        Execute("""
            WITH invoice AS (
                INSERT INTO invoices (number, order_id, customer_id, invoice_day, net, vat, gross)
                VALUES (@number, @order, 1, @day, 100, 19, 119) RETURNING id)
            UPDATE orders SET invoice_id = (SELECT id FROM invoice) WHERE id = @order
            """, ("number", number), ("order", id), ("day", DateOnly.ParseExact(deliveredBerlin[..10], "yyyy-MM-dd")));
    }

    public static List<InvoiceRow> Invoices()
    {
        var rows = new List<InvoiceRow>();
        using var connection = new NpgsqlConnection(ConnectionString);
        connection.Open();
        using var command = new NpgsqlCommand("SELECT number, order_id, to_char(invoice_day, 'YYYY-MM-DD'), net, vat, gross FROM invoices ORDER BY number, id", connection);
        using var reader = command.ExecuteReader();
        while (reader.Read())
            rows.Add(new InvoiceRow(reader.GetString(0), reader.GetInt32(1), reader.GetString(2), reader.GetDecimal(3), reader.GetDecimal(4), reader.GetDecimal(5)));
        return rows;
    }

    public static int[] BilledOrders() => Invoices().Select(invoice => invoice.OrderId).Order().ToArray();

    /// <summary>What an auditor checks: every delivered order has exactly one invoice, the order points at it,
    /// and the numbers of the year run from 1 without a gap or a repeat.</summary>
    public static void AssertBilledExactlyOnce(int[] orders, int year = 2026)
    {
        var invoices = Invoices();
        Assert.Equal(orders.Order().ToArray(), invoices.Select(invoice => invoice.OrderId).Order().ToArray());
        Assert.Equal(Enumerable.Range(1, orders.Length).Select(sequence => $"{year}-{sequence:000000}").ToArray(), invoices.Select(invoice => invoice.Number).ToArray());
        Assert.Equal(0L, Scalar<long>("SELECT count(*) FROM orders o WHERE o.status = 'delivered' AND NOT EXISTS (SELECT 1 FROM invoices i WHERE i.id = o.invoice_id AND i.order_id = o.id)"));
    }
}

/// <summary>The folder accounting collects from.</summary>
public static class ExportFolder
{
    public static readonly string DataRoot = Environment.GetEnvironmentVariable("BILLING_DATA") ?? Path.Combine(Path.GetTempPath(), "billing-data");
    public static string Folder => Path.Combine(DataRoot, "export");

    /// <summary>A machine on which the job has never run: no export, and no other file the job may keep there.</summary>
    public static void Wipe()
    {
        if (Directory.Exists(DataRoot))
            foreach (var entry in new DirectoryInfo(DataRoot).EnumerateFileSystemInfos())
            {
                if (entry is DirectoryInfo folder) folder.Delete(recursive: true); else entry.Delete();
            }
        Directory.CreateDirectory(Folder);
        // The container runs under its own user; the folder is shared with whoever collects the files.
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Folder, (UnixFileMode)0b111_111_111);
    }

    public static string[] Files() => Directory.GetFiles(Folder).Select(Path.GetFileName).Order().ToArray()!;

    public static string[] Lines(string day) =>
        File.ReadAllText(Path.Combine(Folder, $"invoices-{day}.csv")).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
}

public sealed record RunResult(int ExitCode, string Output, TimeSpan Duration);

/// <summary>
/// One run of the job, the way a scheduler starts it: a new process, no arguments, and nothing kept from the run before
/// except what the job itself put somewhere durable. BILLING_HOST says what is under test:
/// "exe:C:\path\Billing.Nightly.exe" (the old job on its server) or "image:billing:after" (a new container for every run).
/// </summary>
public sealed class JobRun
{
    private static readonly string Target = Environment.GetEnvironmentVariable("BILLING_HOST") ?? "image:billing:after";
    public static bool IsContainer => Target.StartsWith("image:");
    public static string Image => Target["image:".Length..];
    private static int counter;

    private readonly Process process;
    private readonly Task<string> output, error;
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly string name = $"billing-test-{Environment.ProcessId}-{Interlocked.Increment(ref counter)}";

    /// <param name="nowBerlin">The moment the scheduler starts the run, wall-clock time in Germany.</param>
    /// <param name="orderDelayMs">How long the work on one order takes.</param>
    public static JobRun Start(string nowBerlin, int orderDelayMs = 0, string? database = null, string dockerOptions = "") =>
        new(nowBerlin, orderDelayMs, database, dockerOptions);

    public static RunResult Run(string nowBerlin, int orderDelayMs = 0, string? database = null, string dockerOptions = "") =>
        Start(nowBerlin, orderDelayMs, database, dockerOptions).Wait();

    private JobRun(string nowBerlin, int orderDelayMs, string? database, string dockerOptions)
    {
        var environment = new Dictionary<string, string>
        {
            ["BILLING_NOW"] = Berlin.At(nowBerlin).UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            ["BILLING_ORDER_DELAY_MS"] = orderDelayMs.ToString(CultureInfo.InvariantCulture),
        };

        ProcessStartInfo start;
        if (IsContainer)
        {
            environment["BILLING_DB"] = database ?? Db.ConnectionString;
            environment["BILLING_EXPORT_DIR"] = "/data/export";
            // BILLING_EXTRA_ENV: settings an operator adds to the container, "TZ=Europe/Berlin" for one of the recorded runs.
            foreach (var pair in (Environment.GetEnvironmentVariable("BILLING_EXTRA_ENV") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries))
                environment[pair.Split('=')[0]] = pair.Split('=', 2)[1];
            start = new ProcessStartInfo("docker");
            foreach (var argument in new[] { "run", "--rm", "--name", name, "--network", "host", "-v", $"{ExportFolder.Folder}:/data/export" }) start.ArgumentList.Add(argument);
            foreach (var argument in dockerOptions.Split(' ', StringSplitOptions.RemoveEmptyEntries)) start.ArgumentList.Add(argument);
            foreach (var (key, value) in environment) { start.ArgumentList.Add("-e"); start.ArgumentList.Add($"{key}={value}"); }
            start.ArgumentList.Add(Image);
        }
        else
        {
            // The old job reads its folders and its database from App.config. Only the tests' seams are passed.
            start = new ProcessStartInfo(Target["exe:".Length..]);
            foreach (var (key, value) in environment) start.Environment[key] = value;
            if (database is not null) start.Environment["BILLING_DB"] = database;
        }
        start.RedirectStandardOutput = start.RedirectStandardError = true;
        process = Process.Start(start)!;
        output = process.StandardOutput.ReadToEndAsync();
        error = process.StandardError.ReadToEndAsync();
    }

    public RunResult Wait(int seconds = 120)
    {
        if (!process.WaitForExit(TimeSpan.FromSeconds(seconds)))
        {
            Kill();
            Assert.Fail($"The run was still going after {seconds} s.");
        }
        return new RunResult(process.ExitCode, output.Result + error.Result, watch.Elapsed);
    }

    /// <summary>The machine under the run disappears: SIGKILL for a container, TerminateProcess on Windows.</summary>
    public void Kill()
    {
        if (IsContainer) Shell.Run("docker", $"kill {name}"); else process.Kill();
    }

    /// <summary>The platform asks the run to stop and waits for the grace period: SIGTERM, 30 seconds, then SIGKILL.</summary>
    public void Terminate() => Shell.Run("docker", $"stop -t 30 {name}");
}

public static class Shell
{
    public static (int Exit, string Output) Run(string file, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(file, arguments) { RedirectStandardOutput = true, RedirectStandardError = true })!;
        var error = process.StandardError.ReadToEndAsync();
        var text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, text + error.Result);
    }
}

public static class WaitFor
{
    public static void Invoices(int atLeast, int seconds = 20)
    {
        var watch = Stopwatch.StartNew();
        while (Db.Scalar<long>("SELECT count(*) FROM invoices") < atLeast)
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(seconds)) Assert.Fail($"Fewer than {atLeast} invoices after {seconds} s.");
            Thread.Sleep(20);
        }
    }
}

/// <summary>Every test starts with an empty database and a machine on which the job has never run.</summary>
public abstract class NightlyJobTests
{
    protected NightlyJobTests()
    {
        Db.Reset();
        ExportFolder.Wipe();
    }
}
