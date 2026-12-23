namespace Angebote.ErsterPort;

// Globals.vb, translated.
public static class Globals
{
    public static string Benutzer = "";
    public static string Rolle = "";

    // Set by the list before the quote page opens. 0 = new quote.
    public static int AktAngebotNr = 0;

    public const double MwStSatz = 19;
    public const double ZuschlagBetrag = 3.5;

    public static bool IstLeitung()
    {
        return Rolle == "LEITUNG";
    }
}
