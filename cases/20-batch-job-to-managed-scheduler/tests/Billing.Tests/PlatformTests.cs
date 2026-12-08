using Xunit;

namespace Billing.Tests;

/// <summary>
/// What a managed scheduler does and Task Scheduler on one server never did: it may start a run twice, it replaces
/// the machine under a run, and it learns about a failure from the exit code alone. The old job was never built for
/// this; the tests run against it for the record.
/// </summary>
[Trait("Kind", "Platform")]
public class PlatformTests : NightlyJobTests
{
    private const string Night = "2026-12-02 00:30";

    private static int[] TwentyOrders()
    {
        for (var id = 1; id <= 20; id++) Db.Delivered(id, $"2026-12-01 {8 + id / 2:00}:{id % 2 * 30:00}", customer: 1 + id % 3, net: 10m * id);
        return Enumerable.Range(1, 20).ToArray();
    }

    [Fact(DisplayName = "P1 A second run started while the first is still going: every order is billed once")]
    public void Started_twice()
    {
        var orders = TwentyOrders();

        // A retry, a manual start, or a scheduler that delivers "at least once".
        var first = JobRun.Start(Night, orderDelayMs: 100);
        WaitFor.Invoices(3);
        var second = JobRun.Start(Night, orderDelayMs: 100);
        var results = new[] { first.Wait(), second.Wait() };

        Console.WriteLine($"RECORD P1: {Db.Invoices().Count} invoices for {orders.Length} orders, " +
            $"{Db.Invoices().GroupBy(invoice => invoice.OrderId).Count(group => group.Count() > 1)} orders billed twice, exit codes {results[0].ExitCode} and {results[1].ExitCode}");
        Db.AssertBilledExactlyOnce(orders);
        Assert.Equal(21, ExportFolder.Lines("2026-12-01").Length);
        Assert.All(results, result => Assert.Equal(0, result.ExitCode));
    }

    [Fact(DisplayName = "P2 Killed in the middle and started again: every order billed once, the export complete")]
    public void Killed_and_started_again()
    {
        var orders = TwentyOrders();

        var run = JobRun.Start(Night, orderDelayMs: 150);
        WaitFor.Invoices(6);
        run.Kill();
        run.Wait();
        var afterKill = Db.Invoices().Count;

        var again = JobRun.Run("2026-12-02 00:34");

        Console.WriteLine($"RECORD P2: {afterKill} invoices at the kill, {Db.Invoices().Count} invoices for {orders.Length} orders after the second run, " +
            $"{(File.Exists(Path.Combine(ExportFolder.Folder, "invoices-2026-12-01.csv")) ? ExportFolder.Lines("2026-12-01").Length - 1 : -1)} lines in the export");
        Assert.Equal(0, again.ExitCode);
        Db.AssertBilledExactlyOnce(orders);
        Assert.Equal(21, ExportFolder.Lines("2026-12-01").Length);
    }

    [Fact(DisplayName = "P3 A run that cannot reach the database ends with a non-zero exit code")]
    public void Failure_is_an_exit_code()
    {
        var run = JobRun.Run(Night, database: "Host=localhost;Port=1;Database=billing;Username=billing;Password=billing;Timeout=3");

        Console.WriteLine($"RECORD P3: exit code {run.ExitCode}");
        Assert.NotEqual(0, run.ExitCode);
    }
}
