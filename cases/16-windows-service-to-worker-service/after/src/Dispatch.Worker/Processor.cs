using System.Globalization;
using System.Text;
using Microsoft.Extensions.Options;

namespace Dispatch;

/// <summary>
/// Order files arrive in "inbox". Each becomes a dispatch list in "outbox" and one line in the ledger.
/// Input:  OrderNo;Customer;Quantity;UnitPrice      Output:  OrderNo;Customer;Total  and a closing SUMME line.
/// </summary>
public sealed class Processor(IOptions<DispatchOptions> options, ILogger<Processor> logger)
{
    private const string Crlf = "\r\n"; // the receiving system is a Windows program and expects it
    private static readonly EnumerationOptions AnyCase = new() { MatchCasing = MatchCasing.CaseInsensitive };

    private readonly DispatchOptions _options = options.Value;
    private readonly CultureInfo _culture = new(options.Value.Culture);
    private readonly Encoding _ansi = Encoding.GetEncoding(1252);

    private string Folder(string name) => Path.Combine(_options.DataRoot, name);
    private string Ledger => Path.Combine(_options.DataRoot, "ledger.csv");
    private string OutputFor(string name) => Path.Combine(Folder("outbox"), Path.GetFileNameWithoutExtension(name) + ".out.csv");

    /// <summary>Null when the folders are there and writable, otherwise the reason.</summary>
    public static string? CheckFolders(DispatchOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.DataRoot)) return "Dispatch__DataRoot is not set.";
        try
        {
            foreach (var name in new[] { "inbox", "work", "outbox", "archive", "rejected" })
            {
                var folder = Directory.CreateDirectory(Path.Combine(options.DataRoot, name)).FullName;
                var probe = Path.Combine(folder, ".probe-" + Guid.NewGuid().ToString("N"));
                File.WriteAllBytes(probe, []);
                File.Delete(probe);
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"{options.DataRoot} is not writable for user {Environment.UserName}: {ex.Message}";
        }
    }

    /// <summary>
    /// After a kill, a file may be left in "work" and a half-written list next to the finished ones.
    /// The ledger decides: a file it names is done, any other goes back to the inbox.
    /// </summary>
    public void Recover()
    {
        foreach (var temporary in Directory.GetFiles(Folder("outbox"), "*.tmp")) File.Delete(temporary);

        var done = File.Exists(Ledger)
            ? File.ReadAllLines(Ledger, _ansi).Select(line => line.Split(';')[1]).ToHashSet(StringComparer.OrdinalIgnoreCase)
            : [];
        foreach (var work in Directory.GetFiles(Folder("work")))
        {
            var name = Path.GetFileName(work);
            if (done.Contains(name))
            {
                File.Move(work, Path.Combine(Folder("archive"), name), overwrite: true);
            }
            else
            {
                File.Delete(OutputFor(name));
                File.Move(work, Path.Combine(Folder("inbox"), name), overwrite: true);
            }
            logger.LogWarning("Recovered {File}: {State}", name, done.Contains(name) ? "already in the ledger, archived" : "returned to the inbox");
        }
    }

    public async Task ProcessInboxAsync(CancellationToken stop)
    {
        // Windows did three things here without being asked: "*.csv" matched "EXPORT.CSV", NTFS returned the names
        // sorted, and a file the sender still had open could not be moved. Linux does none of them.
        var quietSince = DateTime.UtcNow.AddMilliseconds(-_options.QuietPeriodMilliseconds);
        var files = new DirectoryInfo(Folder("inbox")).EnumerateFiles("*.csv", AnyCase)
            .Where(file => file.LastWriteTimeUtc <= quietSince)
            .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var file in files)
        {
            if (stop.IsCancellationRequested) return;
            var name = file.Name;
            var work = Path.Combine(Folder("work"), name);
            try
            {
                File.Move(file.FullName, work);
            }
            catch (IOException)
            {
                continue; // gone or locked: next pass
            }

            try
            {
                await ProcessFileAsync(work, name, stop);
            }
            catch (OperationCanceledException)
            {
                // Asked to stop in the middle of a file: give it back untouched and leave at once.
                File.Delete(OutputFor(name) + ".tmp");
                File.Move(work, file.FullName);
                logger.LogInformation("Stopping: {File} returned to the inbox", name);
                return;
            }
            catch (FormatException ex)
            {
                File.Move(work, Path.Combine(Folder("rejected"), name), overwrite: true);
                File.WriteAllText(Path.Combine(Folder("rejected"), name + ".error.txt"), ex.Message);
                logger.LogWarning("Rejected {File}: {Reason}", name, ex.Message);
            }
        }
    }

    private async Task ProcessFileAsync(string work, string name, CancellationToken stop)
    {
        var rows = new List<(string OrderNo, string Customer, decimal Total)>();
        var lines = File.ReadAllLines(work, _ansi);
        for (var i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim().Length == 0) continue;
            var fields = lines[i].Split(';');
            if (fields.Length != 4) throw new FormatException($"Line {i + 1}: expected 4 fields, found {fields.Length}.");
            if (!int.TryParse(fields[2], NumberStyles.Integer, _culture, out var quantity)) throw new FormatException($"Line {i + 1}: '{fields[2]}' is not a quantity.");
            if (!decimal.TryParse(fields[3], NumberStyles.Number, _culture, out var price)) throw new FormatException($"Line {i + 1}: '{fields[3]}' is not a price.");
            rows.Add((fields[0], fields[1], quantity * price));
        }

        // Written under another name and renamed when complete: the outbox never shows half a list.
        var output = OutputFor(name);
        decimal sum = 0;
        await using (var writer = new StreamWriter(output + ".tmp", false, _ansi) { NewLine = Crlf })
        {
            foreach (var row in rows)
            {
                await Task.Delay(_options.SimulatedWorkPerLineMilliseconds, stop);
                writer.WriteLine($"{row.OrderNo};{row.Customer};{row.Total.ToString("N2", _culture)}");
                sum += row.Total;
            }
            writer.WriteLine($"SUMME;;{sum.ToString("N2", _culture)}");
        }
        File.Move(output + ".tmp", output, overwrite: true);

        var number = File.Exists(Ledger) ? File.ReadAllLines(Ledger, _ansi).Length + 1 : 1;
        File.AppendAllText(Ledger, $"{number};{name};{rows.Count};{sum.ToString("N2", _culture)}{Crlf}", _ansi);
        File.Move(work, Path.Combine(Folder("archive"), name), overwrite: true);
        logger.LogInformation("Processed {File}: {Lines} lines, ledger number {Number}", name, rows.Count, number);
    }
}
