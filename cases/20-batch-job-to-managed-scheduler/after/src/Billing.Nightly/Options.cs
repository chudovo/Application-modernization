using System.Globalization;

namespace Billing;

public sealed record Options(string Database, string ExportFolder, TimeZoneInfo Zone, DateTimeOffset Now, int OrderDelayMs)
{
    public static Options FromEnvironment()
    {
        // The business day is a day in Germany. It is named here and nowhere else: not by the clock of the
        // container, which is UTC, and not by the time zone setting of the database session.
        var zoneName = Environment.GetEnvironmentVariable("BILLING_TIME_ZONE") ?? "Europe/Berlin";
        TimeZoneInfo zone;
        try { zone = TimeZoneInfo.FindSystemTimeZoneById(zoneName); }
        catch (Exception error) { throw new InvalidOperationException($"Time zone '{zoneName}' is not available in this image: {error.Message}"); }

        // BILLING_NOW is the seam for the tests, the same one the old job has.
        var fixedNow = Environment.GetEnvironmentVariable("BILLING_NOW");
        var now = fixedNow is null
            ? DateTimeOffset.UtcNow
            : DateTimeOffset.Parse(fixedNow, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal);

        return new Options(
            Required("BILLING_DB"),
            Required("BILLING_EXPORT_DIR"),
            zone,
            now,
            int.Parse(Environment.GetEnvironmentVariable("BILLING_ORDER_DELAY_MS") ?? "0"));
    }

    private static string Required(string variable) =>
        Environment.GetEnvironmentVariable(variable) is { Length: > 0 } value
            ? value
            : throw new InvalidOperationException($"{variable} is not set.");

    public DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(Now, Zone).DateTime);

    /// <summary>The moment a day begins in the business time zone. Germany changes its clocks at 02:00 and 03:00,
    /// so midnight exists exactly once on every day, and a day is 23, 24 or 25 hours long.</summary>
    public DateTime StartOf(DateOnly day)
    {
        var midnight = day.ToDateTime(TimeOnly.MinValue);
        return new DateTimeOffset(midnight, Zone.GetUtcOffset(midnight)).UtcDateTime;
    }
}
