using System.Globalization;

// 10,000 random quote lines. The desktop application computes them with its own functions (modRechnen, called in
// its own process); the two web versions compute them with theirs. Every result is compared bit for bit.
public static class Arithmetic
{
    public static int Run()
    {
        var random = new Random(20261223);
        int[] packs = [25, 50, 100, 200, 500];
        double[] discounts = [0, 2, 2.5, 3, 5, 7.5, 10, 12.5];
        const int count = 10_000;
        int lineFirst = 0, surchargeFirst = 0, totalFirst = 0, totalAfter = 0, centsOff = 0;
        double largest = 0, sumOff = 0, sumGross = 0;

        using var desk = new WinFormsDesk();
        double Old(string function, params object[] values) =>
            double.Parse(desk.Call(["call", "Rechnen", function, .. values.Select(v => Convert.ToString(v, CultureInfo.InvariantCulture))]), CultureInfo.InvariantCulture);

        for (var i = 0; i < count; i++)
        {
            var menge = random.Next(1, 3000);
            var preis = random.Next(40, 25000) / 100.0;       // 0.40 to 249.99 per 100 pieces
            var ve = packs[random.Next(packs.Length)];
            var prozent = discounts[random.Next(discounts.Length)];

            var betrag = Old("Positionsbetrag", menge, preis);
            var zuschlag = Old("Zuschlag", menge, ve);
            var summe = 0.0 + betrag + zuschlag;
            var netto = summe - Old("Rabattbetrag", summe, prozent);
            var brutto = netto + Old("MwSt", netto);

            var betragA = Angebote.Web.Rechnen.Positionsbetrag(menge, preis);
            var zuschlagA = Angebote.Web.Rechnen.Zuschlag(menge, ve);
            var summeA = 0.0 + betragA + zuschlagA;
            var nettoA = summeA - Angebote.Web.Rechnen.Rabattbetrag(summeA, prozent);
            var bruttoA = nettoA + Angebote.Web.Rechnen.MwSt(nettoA);
            if (BitConverter.DoubleToInt64Bits(bruttoA) != BitConverter.DoubleToInt64Bits(brutto) || betragA != betrag || zuschlagA != zuschlag) totalAfter++;

            var betragF = Angebote.ErsterPort.Rechnen.Positionsbetrag(menge, preis);
            var zuschlagF = Angebote.ErsterPort.Rechnen.Zuschlag(menge, ve);
            var summeF = 0.0 + betragF + zuschlagF;
            var nettoF = summeF - Angebote.ErsterPort.Rechnen.Rabattbetrag(summeF, prozent);
            var bruttoF = nettoF + Angebote.ErsterPort.Rechnen.MwSt(nettoF);
            if (betragF != betrag) lineFirst++;
            if (zuschlagF != zuschlag) surchargeFirst++;
            var off = Math.Round(bruttoF - brutto, 2);
            if (off != 0)
            {
                totalFirst++;
                if (Math.Abs(off) <= 0.03) centsOff++;
                largest = Math.Max(largest, Math.Abs(off));
                sumOff += off;
            }
            sumGross += brutto;
        }

        string N(double v) => v.ToString("#,##0.00", CultureInfo.InvariantCulture);
        Console.WriteLine($"{count:#,##0} random quote lines, gross total {N(sumGross)} EUR on the desktop application");
        Console.WriteLine($"finished version: {count - totalAfter:#,##0} of {count:#,##0} identical to the last bit");
        Console.WriteLine($"first port:       {count - totalFirst:#,##0} of {count:#,##0} with the same gross amount; {totalFirst:#,##0} differ");
        Console.WriteLine($"                  line amount differs in {lineFirst:#,##0}, surcharge differs in {surchargeFirst:#,##0}");
        Console.WriteLine($"                  {centsOff:#,##0} of the differences are 1 to 3 cents, the largest is {N(largest)} EUR, all together {N(sumOff)} EUR");
        return totalAfter == 0 && totalFirst > 0 ? 0 : 1;
    }
}
