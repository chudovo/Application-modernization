using System.Text.Json;
using Xunit;

namespace Billing.Tests;

/// <summary>What only a container can be asked. Not run against the old job.</summary>
[Trait("Kind", "Container")]
public class ContainerTests : NightlyJobTests
{
    private const string Night = "2026-12-02 00:30";

    [Fact(DisplayName = "C1 Asked to stop (SIGTERM), the run ends within seconds with a non-zero exit code, and the next run finishes the work")]
    public void Sigterm()
    {
        for (var id = 1; id <= 20; id++) Db.Delivered(id, $"2026-12-01 {8 + id / 2:00}:{id % 2 * 30:00}");

        var run = JobRun.Start(Night, orderDelayMs: 150);
        WaitFor.Invoices(4);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        run.Terminate();
        var stopped = run.Wait();
        var billedAtStop = Db.Invoices().Count;
        var halfDone = Db.Scalar<long>("SELECT count(*) FROM invoices i WHERE NOT EXISTS (SELECT 1 FROM orders o WHERE o.invoice_id = i.id)");

        var next = JobRun.Run("2026-12-02 00:36");
        Console.WriteLine($"RECORD C1: stopped after {watch.Elapsed.TotalSeconds:0.0} s with exit code {stopped.ExitCode}, {billedAtStop} invoices for 20 orders, " +
            $"{halfDone} of them without the mark on the order; {Db.Invoices().Count} invoices after the next run");

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"The stop took {watch.Elapsed.TotalSeconds:0.0} s.");
        // Exit code 0 would tell the scheduler that the night is done.
        Assert.NotEqual(0, stopped.ExitCode);
        Assert.NotEqual(137, stopped.ExitCode);
        Assert.InRange(billedAtStop, 4, 19);
        Assert.Equal(0L, halfDone);
        Assert.Equal(0, next.ExitCode);
        Db.AssertBilledExactlyOnce(Enumerable.Range(1, 20).ToArray());
        Assert.Equal(21, ExportFolder.Lines("2026-12-01").Length);
    }

    [Fact(DisplayName = "C2 Runs as a non-root user on a read-only file system")]
    public void Restricted()
    {
        Db.Delivered(1, "2026-12-01 10:00");
        var user = Shell.Run("docker", $"inspect -f {{{{.Config.User}}}} {JobRun.Image}").Output.Trim();

        var run = JobRun.Run(Night, dockerOptions: "--read-only --cap-drop ALL --security-opt no-new-privileges");

        Assert.True(user is not ("" or "0" or "root"), $"The image runs as '{user}'.");
        Assert.True(run.ExitCode == 0, run.Output);
        Assert.Equal([1], Db.BilledOrders());
        Assert.Equal(2, ExportFolder.Lines("2026-12-01").Length);
    }

    [Fact(DisplayName = "C3 The log is JSON lines on standard output, one line per billed day with the number of invoices")]
    public void Log_lines()
    {
        Db.Delivered(1, "2026-12-01 10:00");
        Db.Delivered(2, "2026-12-01 11:00");

        var run = JobRun.Run(Night);

        var lines = run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(lines);
        var entries = lines.Select(line => JsonDocument.Parse(line).RootElement).ToArray();
        var day = Assert.Single(entries, entry => entry.TryGetProperty("day", out _));
        Assert.Equal("2026-12-01", day.GetProperty("day").GetString());
        Assert.Equal(2, day.GetProperty("invoices").GetInt32());
    }

    [Fact(DisplayName = "C4 A failed run says why in its last log line")]
    public void Failure_is_logged()
    {
        var run = JobRun.Run(Night, database: "Host=localhost;Port=1;Database=billing;Username=billing;Password=billing;Timeout=3");

        Assert.Equal(1, run.ExitCode);
        var last = JsonDocument.Parse(run.Output.Split('\n', StringSplitOptions.RemoveEmptyEntries)[^1]).RootElement;
        Assert.Equal("error", last.GetProperty("level").GetString());
    }
}
