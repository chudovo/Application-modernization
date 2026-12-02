using System.Diagnostics;
using System.Text;
using Xunit;

[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace Dispatch.Tests;

/// <summary>The data folders as the ERP and the receiving system see them. Nothing here knows which version is running.</summary>
public sealed class DataFolders
{
    public static readonly Encoding Ansi = CreateAnsi();
    private static Encoding CreateAnsi()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(1252);
    }

    public DataFolders(string root)
    {
        Root = root;
        foreach (var name in new[] { "inbox", "work", "outbox", "archive", "rejected" })
        {
            var folder = Directory.CreateDirectory(Path.Combine(root, name)).FullName;
            // The container runs under its own user; the folders are shared with whoever delivers the files.
            if (!OperatingSystem.IsWindows()) TryOpenUp(folder);
        }
        if (!OperatingSystem.IsWindows()) TryOpenUp(root);
    }

    private static void TryOpenUp(string folder)
    {
        try { File.SetUnixFileMode(folder, (UnixFileMode)0b111_111_111); } catch (UnauthorizedAccessException) { }
    }

    public string Root { get; }
    public string Inbox(string name) => Path.Combine(Root, "inbox", name);
    public string Work(string name) => Path.Combine(Root, "work", name);
    public string Archive(string name) => Path.Combine(Root, "archive", name);
    public string Rejected(string name) => Path.Combine(Root, "rejected", name);
    public string Output(string name) => Path.Combine(Root, "outbox", Path.GetFileNameWithoutExtension(name) + ".out.csv");

    /// <summary>Delivers a file the way a copy does: under its final name, written in one go, in Windows-1252.</summary>
    public void Deliver(string name, params string[] lines) => Deliver(name, DateTime.UtcNow, lines);

    public void Deliver(string name, DateTime writtenUtc, params string[] lines)
    {
        File.WriteAllBytes(Inbox(name), Ansi.GetBytes(string.Join("\r\n", lines) + "\r\n"));
        File.SetLastWriteTimeUtc(Inbox(name), writtenUtc);
    }

    /// <summary>Ledger lines: number;file;lines;total. Read while the service may be appending.</summary>
    public List<string[]> Ledger()
    {
        var path = Path.Combine(Root, "ledger.csv");
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return [];
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var reader = new StreamReader(stream, Ansi);
                return reader.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r').Split(';')).ToList();
            }
            catch (IOException) when (attempt < 20) { Thread.Sleep(100); }
        }
    }

    public List<string[]> LedgerFor(string name) => Ledger().Where(entry => entry[1].Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();

    public async Task<string[]> WaitForLedgerAsync(string name, int seconds = 30)
    {
        await Wait.UntilAsync(() => LedgerFor(name).Count > 0, seconds, $"{name} did not reach the ledger.");
        return LedgerFor(name)[0];
    }

    public byte[] OutputBytes(string name) => File.ReadAllBytes(Output(name));
    public string[] OutputLines(string name) => Ansi.GetString(OutputBytes(name)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line => line.TrimEnd('\r')).ToArray();
}

public static class Wait
{
    public static async Task UntilAsync(Func<bool> condition, int seconds, string otherwise)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            try { if (condition()) return; } catch (IOException) { }
            await Task.Delay(100);
        }
        Assert.Fail(otherwise);
    }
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

    public static (int Exit, string Output) Docker(string arguments) => Run("docker", arguments);
}

/// <summary>
/// Stop, start and kill, as an operator or a platform does it. DISPATCH_HOST says what is under test:
/// "windows-service:Dispatch" (sc.exe, taskkill) or "container:dispatch" (docker).
/// </summary>
public static class ServiceHost
{
    private static readonly string[] Target = (Environment.GetEnvironmentVariable("DISPATCH_HOST") ?? "container:dispatch").Split(':');
    private static bool IsWindowsService => Target[0] == "windows-service";
    private static string Name => Target[1];

    public static TimeSpan Stop()
    {
        var watch = Stopwatch.StartNew();
        if (IsWindowsService)
        {
            Shell.Run("sc.exe", $"stop {Name}");
            WaitForState("STOPPED", 150);
        }
        else
        {
            // No -t: the grace period is the platform's default, ten seconds in Docker.
            var (exit, text) = Shell.Docker($"stop {Name}");
            Assert.True(exit == 0, text);
        }
        return watch.Elapsed;
    }

    public static void Start()
    {
        if (IsWindowsService)
        {
            Shell.Run("sc.exe", $"start {Name}");
            WaitForState("RUNNING", 30);
        }
        else
        {
            var (exit, text) = Shell.Docker($"start {Name}");
            Assert.True(exit == 0, text);
        }
    }

    public static void Kill()
    {
        if (IsWindowsService)
        {
            var pid = Shell.Run("sc.exe", $"queryex {Name}").Output.Split('\n').First(line => line.Contains("PID")).Split(':')[1].Trim();
            Shell.Run("taskkill.exe", $"/F /PID {pid}");
            WaitForState("STOPPED", 30);
        }
        else
        {
            var (exit, text) = Shell.Docker($"kill {Name}");
            Assert.True(exit == 0, text);
        }
    }

    private static void WaitForState(string state, int seconds)
    {
        var watch = Stopwatch.StartNew();
        while (watch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            if (Shell.Run("sc.exe", $"query {Name}").Output.Contains(state)) return;
            Thread.Sleep(250);
        }
        Assert.Fail($"The service did not reach {state} in {seconds} s.");
    }
}
