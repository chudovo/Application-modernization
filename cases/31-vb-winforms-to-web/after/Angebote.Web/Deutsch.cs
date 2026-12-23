using System.Globalization;

namespace Angebote.Web;

/// <summary>What people type and read. The desktop application took this from Windows; here it is written down.</summary>
public static class Deutsch
{
    public static readonly CultureInfo Kultur = CultureInfo.GetCultureInfo("de-DE");

    public static string Betrag(double wert) => wert.ToString("#,##0.00", Kultur);

    public static string Datum(DateTime tag) => tag.ToString("dd.MM.yyyy", Kultur);

    /// <summary>A stored date (yyyy-MM-dd) as it is shown.</summary>
    public static string Datum(string gespeichert) => Datum(DateTime.ParseExact(gespeichert, "yyyy-MM-dd", CultureInfo.InvariantCulture));

    /// <summary>A number as Visual Basic wrote it into a text box: 2,5 and 10.</summary>
    public static string Zahl(double wert) => wert.ToString("G15", Kultur);

    /// <summary>
    /// A decimal number with a comma. The desktop application also took 1.5, read the point as a thousands
    /// separator and made 15 of it; this does not.
    /// </summary>
    public static bool Zahl(string text, out double wert) =>
        double.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign | NumberStyles.AllowLeadingWhite | NumberStyles.AllowTrailingWhite, Kultur, out wert);

    public static bool Ganzzahl(string text, out int wert) =>
        int.TryParse(text, NumberStyles.Integer | NumberStyles.AllowThousands, Kultur, out wert);

    public static bool Datum(string text, out DateTime tag) =>
        DateTime.TryParseExact((text ?? "").Trim(), ["d.M.yyyy"], Kultur, DateTimeStyles.None, out tag);

    /// <summary>
    /// "Contains", as the search of the desktop application compared: Option Compare Text, which is the
    /// comparison of the German regional settings without regard to case.
    /// </summary>
    public static bool Enthaelt(string text, string suche) =>
        Kultur.CompareInfo.IndexOf(text ?? "", suche ?? "", CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth) >= 0;

    public static bool Gleich(string a, string b) =>
        string.Compare(a ?? "", b ?? "", Kultur, CompareOptions.IgnoreCase | CompareOptions.IgnoreKanaType | CompareOptions.IgnoreWidth) == 0;
}
