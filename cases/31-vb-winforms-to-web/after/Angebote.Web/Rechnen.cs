namespace Angebote.Web;

/// <summary>
/// The arithmetic of modRechnen, with what Visual Basic did written out.
/// The numbers of fifteen years of quotes were made this way, so this is the rule, not an approximation of it.
/// </summary>
public static class Rechnen
{
    public const double MwStSatz = 19;
    public const double ZuschlagBetrag = 3.5;

    /// <summary>Most pieces a quote may have: the total was a 16-bit Integer in Visual Basic 6.</summary>
    public const int HoechsteStueckzahl = short.MaxValue;

    /// <summary>
    /// <c>CLng(wert * 100) / 100</c>. CLng rounds, and it rounds a half to the even neighbour:
    /// 322.5 becomes 322 and 537.5 becomes 538. A C# cast cuts off instead. The division is a floating-point one.
    /// </summary>
    public static double Runden(double wert) => Math.Round(wert * 100, MidpointRounding.ToEven) / 100;

    /// <summary>Prices are per 100 pieces.</summary>
    public static double Positionsbetrag(int menge, double preisPro100) => Runden(menge * preisPro100 / 100);

    /// <summary>
    /// Surcharge below half a packing unit. In Visual Basic <c>/</c> between two Integers is a floating-point division:
    /// 30 / 50 is 0.6. In C# it is 0.
    /// </summary>
    public static double Zuschlag(int menge, int ve) => (double)menge / ve < 0.5 ? ZuschlagBetrag : 0;

    public static double Rabattbetrag(double summe, double prozent) => Runden(summe * prozent / 100);

    public static double MwSt(double netto) => Runden(netto * MwStSatz / 100);
}
