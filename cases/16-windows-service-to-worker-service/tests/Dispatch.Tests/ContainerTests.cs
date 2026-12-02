using System.Diagnostics;
using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Dispatch.Tests;

/// <summary>
/// What a container platform expects of a worker that the Service Control Manager never asked of a Windows service.
/// Needs Docker. The image under test is DISPATCH_IMAGE. Each test starts its own container on its own data folder.
/// </summary>
[Trait("Kind", "Container")]
public class ContainerTests(ITestOutputHelper output) : IDisposable
{
    private static readonly string Image = Environment.GetEnvironmentVariable("DISPATCH_IMAGE") ?? "dispatch:after";
    private readonly string _name = "dispatch-test-" + Guid.NewGuid().ToString("N")[..8];
    private readonly DataFolders _data = new(Path.Combine(Environment.GetEnvironmentVariable("DISPATCH_TEST_ROOT") ?? Path.GetTempPath(), "dispatch-" + Guid.NewGuid().ToString("N")[..8]));

    // How a careful platform runs a container: read-only file system, no privileges, data in a mounted folder.
    private const string Restrictions = "--read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges";

    private void Run(string mountMode = "", string extra = "")
    {
        var (exit, text) = Shell.Docker($"run -d --name {_name} {Restrictions} -e Dispatch__DataRoot=/data -e Dispatch__PollMilliseconds=500 " +
            $"-e Dispatch__QuietPeriodMilliseconds=3000 -e Dispatch__SimulatedWorkPerLineMilliseconds=50 -v {_data.Root}:/data{mountMode} {extra} {Image}");
        Assert.True(exit == 0, text);
    }

    private string Inspect(string format) => Shell.Docker($"inspect -f \"{format}\" {_name}").Output.Trim();
    private string Logs() => Shell.Docker($"logs {_name}").Output;

    private async Task<int> WaitForExitAsync(int seconds)
    {
        await Wait.UntilAsync(() => Inspect("{{.State.Running}}") == "false", seconds, $"The container is still running after {seconds} s.\n{Logs()}");
        return int.Parse(Inspect("{{.State.ExitCode}}"));
    }

    public void Dispose()
    {
        Shell.Docker($"rm -f {_name}");
        try { Directory.Delete(_data.Root, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private static readonly DateTime AWhileAgo = DateTime.UtcNow.AddSeconds(-30);

    [Fact]
    public async Task Processes_a_file_on_a_read_only_file_system_without_privileges()
    {
        Run();
        _data.Deliver("orders.csv", AWhileAgo, "4711;Müller & Söhne GmbH;3;1.234,50");

        await _data.WaitForLedgerAsync("orders.csv", 20);

        Assert.Equal(["4711;Müller & Söhne GmbH;3.703,50", "SUMME;;3.703,50"], _data.OutputLines("orders.csv"));
    }

    [Fact]
    public void Does_not_run_as_root()
    {
        var user = Shell.Docker($"image inspect -f \"{{{{.Config.User}}}}\" {Image}").Output.Trim();

        Assert.False(user is "" or "0" or "root" or "0:0", $"The image runs as '{user}'.");
    }

    [Fact]
    public async Task Writes_its_log_as_JSON_lines_to_standard_output()
    {
        Run();
        _data.Deliver("orders.csv", AWhileAgo, "4711;Kunde A;1;1,00");
        await _data.WaitForLedgerAsync("orders.csv", 20);
        await Task.Delay(500);

        var lines = Logs().Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.NotEmpty(lines);
        Assert.All(lines, line => JsonDocument.Parse(line));
        Assert.Contains(lines, line => line.Contains("orders.csv"));
    }

    [Fact]
    public async Task Exits_with_an_error_when_it_cannot_write_to_its_data_folder()
    {
        Run(mountMode: ":ro");

        var exitCode = await WaitForExitAsync(10);

        Assert.NotEqual(0, exitCode);
        Assert.Contains("/data", Logs());
    }

    [Fact]
    public async Task Exits_with_an_error_when_it_can_no_longer_do_its_work_and_keeps_the_file()
    {
        Run();
        _data.Deliver("first.csv", AWhileAgo, "4711;Kunde A;1;1,00");
        await _data.WaitForLedgerAsync("first.csv", 20);

        // Somebody tidies up the share and removes a folder the worker writes to.
        Directory.Delete(Path.Combine(_data.Root, "outbox"), true);
        _data.Deliver("second.csv", AWhileAgo, "4712;Kunde B;1;1,00");

        var exitCode = await WaitForExitAsync(15);

        Assert.NotEqual(0, exitCode);
        Assert.True(File.Exists(_data.Inbox("second.csv")) || File.Exists(_data.Work("second.csv")), "The order file is gone.");
    }

    [Fact]
    public async Task Stops_at_once_in_the_middle_of_a_file_and_exits_with_code_0()
    {
        Run();
        _data.Deliver("long.csv", AWhileAgo, Enumerable.Range(1, 240).Select(i => $"{5000 + i};Kunde {i};1;10,00").ToArray());
        await Wait.UntilAsync(() => File.Exists(_data.Work("long.csv")), 20, "The file was not taken into work.");
        await Task.Delay(1000);

        var watch = Stopwatch.StartNew();
        Shell.Docker($"stop {_name}");
        output.WriteLine($"STOP {Image} took {watch.Elapsed.TotalSeconds:0.0} s, exit code {Inspect("{{.State.ExitCode}}")}");

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"docker stop took {watch.Elapsed.TotalSeconds:0.0} s.");
        Assert.Equal("0", Inspect("{{.State.ExitCode}}"));
        Assert.True(File.Exists(_data.Inbox("long.csv")), "The file was not returned to the inbox.");
        Assert.False(File.Exists(_data.Output("long.csv")));
    }
}
