using Xunit;

namespace Billing.Tests;

/// <summary>
/// What the nightly job has done for years, written down as what the shop, accounting and an auditor can see:
/// rows in the database and files in the export folder. Both versions must pass all of it.
/// The run of the night to 2 December 2026 starts at 00:30 and bills 1 December.
/// </summary>
[Trait("Kind", "Scenario")]
public class Scenarios : NightlyJobTests
{
    private const string Night = "2026-12-02 00:30";

    [Fact(DisplayName = "01 Every order delivered yesterday gets one invoice with net, VAT and gross")]
    public void Yesterday_is_billed()
    {
        Db.Delivered(1, "2026-12-01 09:15", customer: 1, lines: [("A-100", 3, 19.99m), ("B-200", 1, 5.00m)]);
        Db.Delivered(2, "2026-12-01 14:00", customer: 2, net: 0.05m);
        Db.Delivered(3, "2026-12-01 18:40", customer: 3, net: 1250m);

        var run = JobRun.Run(Night);

        Assert.Equal(0, run.ExitCode);
        Assert.Equal(
            [
                new InvoiceRow("2026-000001", 1, "2026-12-01", 64.97m, 12.34m, 77.31m),
                new InvoiceRow("2026-000002", 2, "2026-12-01", 0.05m, 0.01m, 0.06m),
                new InvoiceRow("2026-000003", 3, "2026-12-01", 1250.00m, 237.50m, 1487.50m),
            ],
            Db.Invoices());
        Db.AssertBilledExactlyOnce([1, 2, 3]);
    }

    [Fact(DisplayName = "02 Open and cancelled orders are left alone")]
    public void Only_delivered_orders()
    {
        Db.Delivered(1, "2026-12-01 10:00");
        Db.Order(2, "open", null);
        Db.Order(3, "cancelled", null);
        Db.Order(4, "cancelled", Berlin.At("2026-12-01 11:00"));

        JobRun.Run(Night);

        Assert.Equal([1], Db.BilledOrders());
    }

    [Fact(DisplayName = "03 Invoice numbers continue the series of the year, in the order of delivery")]
    public void Numbers_continue()
    {
        Db.AlreadyBilled(90, "2026-11-28 10:00", "2026-000040");
        Db.AlreadyBilled(91, "2026-11-30 10:00", "2026-000041");
        Db.Delivered(7, "2026-12-01 16:00");
        Db.Delivered(5, "2026-12-01 08:00");
        Db.Delivered(6, "2026-12-01 12:00");

        JobRun.Run(Night);

        Assert.Equal(
            [("2026-000042", 5), ("2026-000043", 6), ("2026-000044", 7)],
            Db.Invoices().Where(invoice => invoice.OrderId < 90).Select(invoice => (invoice.Number, invoice.OrderId)).ToArray());
    }

    [Fact(DisplayName = "04 The day ends at midnight in Germany (winter)")]
    public void Day_boundary_in_winter()
    {
        Db.Delivered(1, "2026-12-01 00:10");   // ten minutes into the day: still 30 November in UTC
        Db.Delivered(2, "2026-12-01 12:00");
        Db.Delivered(3, "2026-12-01 23:50");
        Db.Delivered(4, "2026-12-02 00:10");   // delivered before the run starts, but it belongs to the next day

        JobRun.Run(Night);

        Assert.Equal([1, 2, 3], Db.BilledOrders());
        Assert.All(Db.Invoices(), invoice => Assert.Equal("2026-12-01", invoice.Day));
    }

    [Fact(DisplayName = "05 The day ends at midnight in Germany (summer time)")]
    public void Day_boundary_in_summer()
    {
        Db.Delivered(1, "2026-07-14 00:30");   // 13 July, 22:30 in UTC
        Db.Delivered(2, "2026-07-14 01:30");   // 13 July, 23:30 in UTC
        Db.Delivered(3, "2026-07-14 23:30");
        Db.Delivered(4, "2026-07-15 00:15");

        JobRun.Run("2026-07-15 00:30");

        Assert.Equal([1, 2, 3], Db.BilledOrders());
        Assert.All(Db.Invoices(), invoice => Assert.Equal("2026-07-14", invoice.Day));
    }

    [Fact(DisplayName = "12 The day the clocks go back has 25 hours, and all of them are billed")]
    public void Day_of_25_hours()
    {
        Db.Delivered(1, "2026-10-25 00:30");   // still summer time: 24 October, 22:30 in UTC
        Db.Delivered(2, "2026-10-25 02:30");   // the hour that happens twice
        Db.Delivered(3, "2026-10-25 23:30");   // winter time: 22:30 in UTC, 24 hours after the first order
        Db.Delivered(4, "2026-10-26 00:10");

        JobRun.Run("2026-10-26 00:30");

        Assert.Equal([1, 2, 3], Db.BilledOrders());
        Assert.All(Db.Invoices(), invoice => Assert.Equal("2026-10-25", invoice.Day));
    }

    [Fact(DisplayName = "06 A second run in the same night changes nothing")]
    public void Second_run_same_night()
    {
        Db.Delivered(1, "2026-12-01 10:00");
        Db.Delivered(2, "2026-12-01 11:00");
        JobRun.Run(Night);
        var invoices = Db.Invoices();
        var export = ExportFolder.Lines("2026-12-01");
        Assert.Equal(3, export.Length);

        var second = JobRun.Run("2026-12-02 00:55");

        Assert.Equal(0, second.ExitCode);
        Assert.Equal(invoices, Db.Invoices());
        Assert.Equal(export, ExportFolder.Lines("2026-12-01"));
    }

    [Fact(DisplayName = "07 A night that was missed is made up for by the next run")]
    public void Missed_night()
    {
        Db.Delivered(1, "2026-12-01 10:00");
        JobRun.Run(Night);

        // No run in the night to 3 December. The next one is in the night to 4 December.
        Db.Delivered(2, "2026-12-02 10:00");
        Db.Delivered(3, "2026-12-03 10:00");
        Db.Delivered(4, "2026-12-03 15:00");
        JobRun.Run("2026-12-04 00:30");

        Assert.Equal(
            [("2026-000001", 1, "2026-12-01"), ("2026-000002", 2, "2026-12-02"), ("2026-000003", 3, "2026-12-03"), ("2026-000004", 4, "2026-12-03")],
            Db.Invoices().Select(invoice => (invoice.Number, invoice.OrderId, invoice.Day)).ToArray());
        Assert.Equal(["invoices-2026-12-01.csv", "invoices-2026-12-02.csv", "invoices-2026-12-03.csv"], ExportFolder.Files());
        Assert.Equal(2, ExportFolder.Lines("2026-12-02").Length);
        Assert.Equal(3, ExportFolder.Lines("2026-12-03").Length);
    }

    [Fact(DisplayName = "08 Started hours late, the run still bills yesterday and nothing of today")]
    public void Late_start()
    {
        Db.Delivered(1, "2026-12-01 10:00");
        Db.Delivered(2, "2026-12-02 05:30");

        JobRun.Run("2026-12-02 06:45");

        Assert.Equal([1], Db.BilledOrders());
        Assert.Equal(["invoices-2026-12-01.csv"], ExportFolder.Files());
    }

    [Fact(DisplayName = "09 The export file lists the invoices of the day")]
    public void Export_file()
    {
        Db.Delivered(1, "2026-12-01 09:15", customer: 1, lines: [("A-100", 3, 19.99m), ("B-200", 1, 5.00m)]);
        Db.Delivered(2, "2026-12-01 14:00", customer: 3, net: 1250m);

        JobRun.Run(Night);

        Assert.Equal(["invoices-2026-12-01.csv"], ExportFolder.Files());
        Assert.Equal(
            [
                "number;order;customer;net;vat;gross",
                "2026-000001;1;Müller & Söhne GmbH;64.97;12.34;77.31",
                "2026-000002;2;Bäckerei Krause;1250.00;237.50;1487.50",
            ],
            ExportFolder.Lines("2026-12-01"));
    }

    [Fact(DisplayName = "10 A day without deliveries still gets its export file, with the header only")]
    public void Empty_day()
    {
        Db.Delivered(1, "2026-11-28 10:00");   // older than yesterday on a machine that has never run the job: not this run's business

        var run = JobRun.Run(Night);

        Assert.Equal(0, run.ExitCode);
        Assert.Empty(Db.Invoices());
        Assert.Equal(["number;order;customer;net;vat;gross"], ExportFolder.Lines("2026-12-01"));
    }

    [Fact(DisplayName = "11 31 December is billed in the old year's series, 1 January starts a new one")]
    public void Year_change()
    {
        Db.AlreadyBilled(90, "2026-12-30 10:00", "2026-000117");
        Db.Delivered(1, "2026-12-31 23:45");
        JobRun.Run("2027-01-01 00:30");

        Db.Delivered(2, "2027-01-01 13:00");
        JobRun.Run("2027-01-02 00:30");

        Assert.Equal(
            [("2026-000118", 1, "2026-12-31"), ("2027-000001", 2, "2027-01-01")],
            Db.Invoices().Where(invoice => invoice.OrderId < 90).Select(invoice => (invoice.Number, invoice.OrderId, invoice.Day)).ToArray());
    }
}
