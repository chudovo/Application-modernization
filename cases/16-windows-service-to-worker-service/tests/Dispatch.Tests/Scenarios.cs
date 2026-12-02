using Xunit;
using Xunit.Abstractions;

namespace Dispatch.Tests;

/// <summary>
/// What the ERP that delivers the files, the system that collects the lists and the operator who restarts the
/// service rely on. Runs against whatever is watching DISPATCH_DATA: the Windows service or the container.
/// The tests only write files, read files, and stop and start the service.
/// </summary>
public class Scenarios(ITestOutputHelper output)
{
    private static readonly DataFolders Data = new(Environment.GetEnvironmentVariable("DISPATCH_DATA") ?? throw new InvalidOperationException("Set DISPATCH_DATA to the data folder of the service under test."));
    // Each run uses its own file names, so the tests can run against a folder that is already in use.
    private readonly string _run = "t" + Guid.NewGuid().ToString("N")[..6];
    private string Name(string rest) => $"{_run}-{rest}";

    private static string[] Orders(int count) => Enumerable.Range(1, count).Select(i => $"{5000 + i};Kunde {i};1;10,00").ToArray();

    [Fact, Trait("Kind", "Scenario")]
    public async Task An_order_file_becomes_a_dispatch_list_and_is_archived()
    {
        var name = Name("orders.csv");
        Data.Deliver(name, "4711;Nordwind Handel;2;10,00", "4712;Baumarkt Weber;1;5,50");

        await Data.WaitForLedgerAsync(name);

        Assert.Equal(["4711;Nordwind Handel;20,00", "4712;Baumarkt Weber;5,50", "SUMME;;25,50"], Data.OutputLines(name));
        Assert.False(File.Exists(Data.Inbox(name)));
        Assert.False(File.Exists(Data.Work(name)));
        Assert.True(File.Exists(Data.Archive(name)));
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task Umlauts_in_customer_names_arrive_as_they_were_sent()
    {
        var name = Name("umlauts.csv");
        Data.Deliver(name, "4720;Müller & Söhne GmbH;1;1,00", "4721;Gießerei Übersee, Straße 5 – 20 €;1;1,00");

        await Data.WaitForLedgerAsync(name);

        var lines = Data.OutputLines(name);
        Assert.Equal("4720;Müller & Söhne GmbH;1,00", lines[0]);
        Assert.Equal("4721;Gießerei Übersee, Straße 5 – 20 €;1,00", lines[1]);
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task Prices_are_read_and_written_in_German_format()
    {
        var name = Name("prices.csv");
        Data.Deliver(name, "4730;Kunde A;3;1.234,50", "4731;Kunde B;12;0,99");

        var entry = await Data.WaitForLedgerAsync(name);

        Assert.Equal(["4730;Kunde A;3.703,50", "4731;Kunde B;11,88", "SUMME;;3.715,38"], Data.OutputLines(name));
        Assert.Equal("2", entry[2]);
        Assert.Equal("3.715,38", entry[3]);
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task The_dispatch_list_has_Windows_line_endings_and_no_byte_order_mark()
    {
        var name = Name("endings.csv");
        Data.Deliver(name, "4740;Kunde A;1;1,00", "4741;Kunde B;1;1,00");

        await Data.WaitForLedgerAsync(name);

        var bytes = Data.OutputBytes(name);
        Assert.Equal("4740;Kunde A;1,00\r\n4741;Kunde B;1,00\r\nSUMME;;2,00\r\n", DataFolders.Ansi.GetString(bytes));
        Assert.NotEqual(0xEF, bytes[0]);
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task A_file_with_an_upper_case_extension_is_picked_up()
    {
        var name = Name("EXPORT.CSV");
        Data.Deliver(name, "4750;Kunde A;1;1,00");

        await Data.WaitForLedgerAsync(name);

        Assert.Equal(2, Data.OutputLines(name).Length);
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task Other_files_in_the_inbox_are_left_alone()
    {
        var note = Name("readme.txt");
        var name = Name("after-note.csv");
        File.WriteAllText(Data.Inbox(note), "not an order file");
        Data.Deliver(name, "4760;Kunde A;1;1,00");

        await Data.WaitForLedgerAsync(name);

        Assert.True(File.Exists(Data.Inbox(note)));
        File.Delete(Data.Inbox(note));
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task A_file_with_a_bad_line_is_rejected_with_a_reason_and_the_next_file_is_processed()
    {
        var bad = Name("a-bad.csv");
        var good = Name("b-good.csv");
        Data.Deliver(bad, "4770;Kunde A;1;1,00", "4771;Kunde B;zwei;1,00");
        Data.Deliver(good, "4772;Kunde C;1;1,00");

        await Data.WaitForLedgerAsync(good);
        await Wait.UntilAsync(() => File.Exists(Data.Rejected(bad + ".error.txt")), 10, "No reason was written for the rejected file.");

        Assert.Equal("Line 2: 'zwei' is not a quantity.", File.ReadAllText(Data.Rejected(bad + ".error.txt")));
        Assert.True(File.Exists(Data.Rejected(bad)));
        Assert.False(File.Exists(Data.Output(bad)));
        Assert.Empty(Data.LedgerFor(bad));
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task The_ledger_numbers_processed_files_without_gaps()
    {
        var first = Name("ledger-1.csv");
        var second = Name("ledger-2.csv");
        Data.Deliver(first, Orders(1));
        var one = await Data.WaitForLedgerAsync(first);
        Data.Deliver(second, Orders(2));
        var two = await Data.WaitForLedgerAsync(second);

        Assert.Equal(int.Parse(one[0]) + 1, int.Parse(two[0]));
        var numbers = Data.Ledger().Select(entry => int.Parse(entry[0])).ToList();
        Assert.Equal(Enumerable.Range(1, numbers.Count), numbers);
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task A_file_the_sender_is_still_writing_is_processed_only_when_it_is_complete()
    {
        var name = Name("slow-copy.csv");
        var lines = Orders(4);

        // A sender that takes its time: half the file, a pause, the rest. It keeps the file open for writing and
        // lets others read it, which is what most copy tools and exports do.
        using (var stream = new FileStream(Data.Inbox(name), FileMode.CreateNew, FileAccess.Write, FileShare.Read))
        {
            stream.Write(DataFolders.Ansi.GetBytes(string.Join("\r\n", lines.Take(2)) + "\r\n"));
            stream.Flush(true);
            await Task.Delay(1500);
            stream.Write(DataFolders.Ansi.GetBytes(string.Join("\r\n", lines.Skip(2)) + "\r\n"));
        }

        var entry = await Data.WaitForLedgerAsync(name);

        Assert.Equal("4", entry[2]);
        Assert.Equal(5, Data.OutputLines(name).Length);
        Assert.Single(Data.LedgerFor(name));
        Assert.False(File.Exists(Data.Rejected(name)));
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task Files_delivered_while_the_service_was_stopped_are_processed_in_the_order_of_their_names()
    {
        ServiceHost.Stop();
        var names = Enumerable.Range(1, 12).Select(i => Name($"export-{i:0000}.csv")).ToList();
        try
        {
            // Delivered in no particular order, all of them a while ago.
            var written = DateTime.UtcNow.AddSeconds(-30);
            foreach (var name in names.OrderBy(name => HashCode.Combine(name, 17))) Data.Deliver(name, written, Orders(1));
        }
        finally
        {
            ServiceHost.Start();
        }

        foreach (var name in names) await Data.WaitForLedgerAsync(name);

        var processed = Data.Ledger().Where(entry => names.Contains(entry[1])).ToList();
        Assert.Equal(names, processed.Select(entry => entry[1]));
        var firstNumber = int.Parse(processed[0][0]);
        Assert.Equal(Enumerable.Range(firstNumber, 12), processed.Select(entry => int.Parse(entry[0])));
    }

    [Fact, Trait("Kind", "Scenario")]
    public async Task Stopping_in_the_middle_of_a_long_file_leaves_no_partial_list_and_nothing_is_lost_or_doubled()
    {
        // 240 lines at 50 ms each: twelve seconds of work, more than the ten Docker allows a container to stop.
        var name = Name("long.csv");
        Data.Deliver(name, DateTime.UtcNow.AddSeconds(-30), Orders(240));
        await Wait.UntilAsync(() => File.Exists(Data.Work(name)), 20, "The file was not taken into work.");
        await Task.Delay(1000);

        TimeSpan stop;
        try
        {
            stop = ServiceHost.Stop();
            output.WriteLine($"STOP in the middle of a file took {stop.TotalSeconds:0.0} s");
            // Whatever is in the outbox now is what the receiving system would collect.
            if (File.Exists(Data.Output(name))) Assert.Equal(241, Data.OutputLines(name).Length);
        }
        finally
        {
            ServiceHost.Start();
        }

        await Data.WaitForLedgerAsync(name, 40);
        Assert.Single(Data.LedgerFor(name));
        Assert.Equal(241, Data.OutputLines(name).Length);
        Assert.False(File.Exists(Data.Work(name)));
        Assert.True(File.Exists(Data.Archive(name)));
    }

    /// <summary>
    /// Not something the old service was ever asked to survive on purpose. A container is: nodes are drained,
    /// memory limits are enforced, a deployment replaces the running copy.
    /// </summary>
    [Fact, Trait("Kind", "Kill")]
    public async Task Killed_in_the_middle_of_a_file_it_processes_the_file_exactly_once_after_the_restart()
    {
        var name = Name("killed.csv");
        Data.Deliver(name, DateTime.UtcNow.AddSeconds(-30), Orders(100));
        await Wait.UntilAsync(() => File.Exists(Data.Work(name)), 20, "The file was not taken into work.");
        await Task.Delay(1500);

        try
        {
            ServiceHost.Kill();
        }
        finally
        {
            ServiceHost.Start();
        }

        await Data.WaitForLedgerAsync(name, 30);
        Assert.Single(Data.LedgerFor(name));
        Assert.Equal(101, Data.OutputLines(name).Length);
        Assert.False(File.Exists(Data.Work(name)));
        Assert.Empty(Directory.GetFiles(Path.Combine(Data.Root, "outbox"), "*.tmp"));
    }
}
