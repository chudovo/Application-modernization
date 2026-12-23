namespace Angebote.ErsterPort;

// Rechnen.vb, translated.
public static class Rechnen
{
    public static double Runden(double wert)
    {
        return (long)(wert * 100) / 100.0;
    }

    public static double Positionsbetrag(int menge, double preisPro100)
    {
        return Runden(menge * preisPro100 / 100);
    }

    public static double Zuschlag(int menge, int ve)
    {
        if (menge / ve < 0.5)
            return 3.5;
        else
            return 0;
    }

    public static double Rabattbetrag(double summe, double prozent)
    {
        return Runden(summe * prozent / 100);
    }

    public static double MwSt(double netto)
    {
        return Runden(netto * 19 / 100);
    }
}
