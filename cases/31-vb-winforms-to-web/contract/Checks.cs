using System.Globalization;

// The contract: 30 checks. Each starts from the same data, signs in as a user would and does what a user does.
// Nothing here knows whether a window or a web page is on the other side.
public sealed class Checks(Func<IDesk> open)
{
    static readonly CultureInfo German = new("de-DE");

    readonly List<IDesk> desks = [];

    IDesk Desk(string user)
    {
        var desk = open();
        desks.Add(desk);
        Equal("", desk.Login(user), "sign-in of " + user);
        return desk;
    }

    public void CloseDesks()
    {
        foreach (var desk in desks) desk.Dispose();
        desks.Clear();
    }

    public IEnumerable<(string Id, string Title, Action Run)> All() =>
    [
        ("B1", "An unknown user is not let in", B1),
        ("B2", "The list shows every quote, the newest first", B2),
        ("B3", "An existing quote opens with its customer, lines and status", B3),
        ("B4", "A new quote with two lines is saved and can be opened again", B4),
        ("B5", "A line added to an existing quote is saved under the name of who did it", B5),
        ("B6", "A discount reduces the net amount, VAT is on what is left", B6),
        ("V1", "A quantity that is no number, or zero, adds no line", V1),
        ("V2", "An unknown article adds no line", V2),
        ("V3", "A blocked customer gets no quote", V3),
        ("V4", "A quote without lines is not saved", V4),
        ("V5", "A discount above 25 % is not saved", V5),
        ("V6", "A date that does not exist is not saved", V6),
        ("K1", "Line amounts are rounded the way they always were", K1),
        ("K2", "The small-quantity surcharge applies below half a packing unit", K2),
        ("K3", "An article number is found however it is typed", K3),
        ("K4", "More than 32,767 pieces in one quote are refused", K4),
        ("K5", "A customer whose block note was never filled in gets a quote", K5),
        ("C1", "A discount of 2,5 is two and a half percent", C1),
        ("C2", "03.04.2027 is the third of April", C2),
        ("C3", "Amounts and dates are shown the German way", C3),
        ("R1", "A clerk cannot approve a quote", R1),
        ("R2", "The head of sales can approve a quote", R2),
        ("R3", "A clerk cannot change an approved quote", R3),
        ("D1", "Over the credit limit: the user is asked, and no means no", D1),
        ("D2", "Over the credit limit: yes saves, and it is on record who said so", D2),
        ("S1", "With two users at work, a quote is recorded under the one who created it", S1),
        ("S2", "With two users at work, each quote gets its own lines", S2),
        ("L1", "Of two people changing the same quote at the same time, one is told and one is saved", L1),
        ("L2", "A quote someone looked at and left can be changed by the next person", L2),
        ("F1", "The search finds Müller, MÜLLER and nobody else, whatever the case", F1),
    ];

    // ---- basics

    void B1()
    {
        using var desk = open();
        Contains("nicht bekannt", desk.Login("dieter"));
    }

    void B2()
    {
        var list = Desk("anna").List();
        Equal("12 von 12 Angeboten", list.Count);
        Equal("12,11,10,9,8,7,6,5,4,3,2,1", string.Join(",", list.Rows.Select(r => r.Nr)));
        Equal("Müller GmbH", list.Rows[0].Kunde);
        Equal("Kassel", list.Rows[0].Ort);
        Equal("freigegeben", list.Rows[9].Status);
    }

    void B3()
    {
        var desk = Desk("carla");
        Equal("", desk.Open(3));
        var screen = desk.Look();
        Equal("Mueller AG", screen.Kunde);
        Equal("freigegeben", screen.Status);
        Equal("5", screen.Rabatt);
        Equal("DIN912-M6X20 400|ANKER-M12 50", string.Join("|", screen.Lines.Select(l => l.ArtNr + " " + l.Menge)));
        Contains("gibt es nicht", desk.Open(99));
    }

    void B4()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        Equal("", desk.AddLine("DIN912-M6X20", "200"));
        Equal("", desk.AddLine("DIN7991-M10X30", "100"));
        var saved = desk.Save();
        True(saved.Ok, "saved: " + saved.Message);
        Equal(13, saved.Nr);
        Equal("13 von 13 Angeboten", desk.List().Count);
        desk.Leave();
        Equal("", desk.Open(13));
        Equal("DIN912-M6X20 200|DIN7991-M10X30 100", string.Join("|", desk.Look().Lines.Select(l => l.ArtNr + " " + l.Menge)));
        Equal("1007|offen|300|37|7.03|44.03|" + DateTime.Today.AddDays(30).ToString("yyyy-MM-dd"),
            Row("SELECT KdNr, Status, Stueck, Netto, MwSt, Brutto, GueltigBis FROM Angebot WHERE Nr = 13"));
    }

    void B5()
    {
        var desk = Desk("bernd");
        Equal("", desk.Open(5));
        Equal("", desk.AddLine("DIN912-M6X20", "200"));
        var saved = desk.Save();
        True(saved.Ok, "saved: " + saved.Message);
        Equal(5, saved.Nr);
        Equal("ANKER-M12 50|DIN934-M8 400|DIN912-M6X20 200", string.Join("|", Seed.Rows("SELECT ArtNr, Menge FROM Position WHERE AngebotNr = 5 ORDER BY Pos").Select(r => r[0] + " " + r[1])));
        Equal("anna|bernd", Row("SELECT AngelegtVon, GeaendertVon FROM Angebot WHERE Nr = 5"));
    }

    void B6()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("DIN7991-M10X30", "500");
        desk.AddLine("DIN912-M6X20", "200");
        desk.Discount("10");
        var saved = desk.Save();
        True(saved.Ok, "saved: " + saved.Message);
        Equal("10|119.7|22.74|142.44", Row("SELECT RabattProzent, Netto, MwSt, Brutto FROM Angebot WHERE Nr = $1", saved.Nr));
    }

    // ---- what the forms refuse

    void V1()
    {
        var desk = Desk("anna");
        desk.New();
        Contains("Menge", desk.AddLine("DIN912-M6X20", "abc"));
        Contains("größer als 0", desk.AddLine("DIN912-M6X20", "0"));
        Equal(0, desk.Look().Lines.Count);
    }

    void V2()
    {
        var desk = Desk("anna");
        desk.New();
        Contains("nicht gefunden", desk.AddLine("DIN999-M99", "100"));
        Equal(0, desk.Look().Lines.Count);
    }

    void V3()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Schraubenhandel Nord");
        desk.AddLine("DIN912-M6X20", "200");
        var saved = desk.Save();
        True(!saved.Ok, "not saved");
        Contains("Kunde gesperrt: Zahlungsverzug seit 03/2026", saved.Message);
        Equal(12L, Seed.Scalar("SELECT COUNT(*) FROM Angebot"));
    }

    void V4()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        var saved = desk.Save();
        True(!saved.Ok, "not saved");
        Contains("keine Positionen", saved.Message);
    }

    void V5()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("DIN912-M6X20", "200");
        desk.Discount("30");
        var saved = desk.Save();
        True(!saved.Ok, "not saved");
        Contains("0 bis 25", saved.Message);
    }

    void V6()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("DIN912-M6X20", "200");
        desk.ValidUntil("31.06.2027");
        var saved = desk.Save();
        True(!saved.Ok, "not saved");
        Contains("kein Datum", saved.Message);
    }

    // ---- what the language did

    void K1()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("DIN933-M8X40", "70");
        desk.AddLine("DIN933-M8X40", "100");
        desk.AddLine("DIN933-M8X40", "250");
        desk.AddLine("DIN934-M8", "150");
        desk.AddLine("DIN934-M8", "250");
        var screen = desk.Look();
        Equal("5,92|8,45|21,12|3,22|5,38", string.Join("|", screen.Lines.Select(l => l.Betrag)));
        Equal("44,09|8,38|52,47", $"{screen.Netto}|{screen.MwSt}|{screen.Brutto}");
    }

    void K2()
    {
        var desk = Desk("anna");
        desk.New();
        desk.AddLine("DIN7991-M10X30", "20");
        desk.AddLine("DIN7991-M10X30", "30");
        desk.AddLine("DIN7991-M10X30", "25");
        Equal("3,50|0,00|0,00", string.Join("|", desk.Look().Lines.Select(l => l.Zuschlag)));
    }

    void K3()
    {
        var desk = Desk("anna");
        desk.New();
        Equal("", desk.AddLine("din912-m6x20", "200"));
        Equal("DIN912-M6X20", desk.Look().Lines.Single().ArtNr);
    }

    void K4()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("DIN125-A8", "20000");
        desk.AddLine("DIN125-A8", "20000");
        var saved = desk.Save();
        True(!saved.Ok, "not saved");
        Contains("Fehler beim Speichern", saved.Message);
        Equal(12L, Seed.Scalar("SELECT COUNT(*) FROM Angebot"));
    }

    void K5()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Brandt Metallbau");
        desk.AddLine("DIN912-M6X20", "200");
        var saved = desk.Save();
        True(saved.Ok, "saved: " + saved.Message);
    }

    // ---- what the regional settings of the workplace did

    void C1()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("ANKER-M12", "100");
        desk.Discount("2,5");
        var saved = desk.Save();
        True(saved.Ok, "saved: " + saved.Message);
        Equal("2.5|180.38", Row("SELECT RabattProzent, Netto FROM Angebot WHERE Nr = $1", saved.Nr));
        desk.Leave();
        desk.Open(saved.Nr);
        Equal("2,5", desk.Look().Rabatt);
    }

    void C2()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("DIN912-M6X20", "200");
        desk.ValidUntil("03.04.2027");
        var saved = desk.Save();
        True(saved.Ok, "saved: " + saved.Message);
        Equal("2027-04-03", Row("SELECT GueltigBis FROM Angebot WHERE Nr = $1", saved.Nr));
    }

    void C3()
    {
        var desk = Desk("anna");
        desk.New();
        Equal(DateTime.Today.AddDays(30).ToString("dd.MM.yyyy"), desk.Look().GueltigBis);
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("ANKER-M12", "2500");
        var screen = desk.Look();
        Equal("185,00|4.625,00", screen.Lines[0].Preis + "|" + screen.Lines[0].Betrag);
        Equal("4.625,00|878,75|5.503,75", $"{screen.Netto}|{screen.MwSt}|{screen.Brutto}");
        True(desk.Save().Ok, "saved");
        var list = desk.List();
        Equal("5.503,75", list.Rows[0].Brutto);
        Equal(DateTime.Today.ToString("dd.MM.yyyy"), list.Rows[0].Datum);
        Equal("13.11.2026", list.Rows[1].Datum);
    }

    // ---- what a disabled button did

    int QuoteBy(IDesk desk)
    {
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("ANKER-M12", "100");
        var saved = desk.Save();
        True(saved.Ok, "saved: " + saved.Message);
        return saved.Nr;
    }

    void R1()
    {
        var desk = Desk("anna");
        var nr = QuoteBy(desk);
        True(!desk.Look().CanApprove, "approval is not offered");
        desk.Approve();
        Equal("offen|", Row("SELECT Status, FreigegebenVon FROM Angebot WHERE Nr = $1", nr));
    }

    void R2()
    {
        var anna = Desk("anna");
        var nr = QuoteBy(anna);
        anna.Leave();
        var carla = Desk("carla");
        Equal("", carla.Open(nr));
        True(carla.Look().CanApprove, "approval is offered");
        var approval = carla.Approve();
        Contains("freigegeben", approval.Message);
        Equal("freigegeben|carla", Row("SELECT Status, FreigegebenVon FROM Angebot WHERE Nr = $1", nr));
        Equal("freigegeben", carla.Look().Status);
    }

    void R3()
    {
        var desk = Desk("anna");
        Equal("", desk.Open(3));
        var screen = desk.Look();
        True(!screen.CanSave, "saving is not offered");
        Contains("Freigegeben von carla", screen.Hinweis);
        desk.Discount("10");
        var saved = desk.Save();
        True(!saved.Ok, "not saved");
        Equal("5|anna", Row("SELECT RabattProzent, GeaendertVon FROM Angebot WHERE Nr = 3"));
    }

    // ---- what a message box did

    void D1()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Hofmann Fördertechnik");
        desk.AddLine("DIN7991-M10X30", "500");
        var saved = desk.Save(answer: false);
        Contains("offene Posten von 1.900,00 EUR bei einem Kreditlimit von 2.000,00 EUR. Trotzdem speichern?", saved.Question);
        True(!saved.Ok, "not saved");
        Equal(12L, Seed.Scalar("SELECT COUNT(*) FROM Angebot"));
    }

    void D2()
    {
        var desk = Desk("anna");
        desk.New();
        desk.Customer("Hofmann Fördertechnik");
        desk.AddLine("DIN7991-M10X30", "500");
        var saved = desk.Save(answer: true);
        Contains("Trotzdem speichern?", saved.Question);
        True(saved.Ok, "saved: " + saved.Message);
        Equal("anna", Row("SELECT LimitBestaetigtVon FROM Angebot WHERE Nr = $1", saved.Nr));
    }

    // ---- what one process per workplace did

    void S1()
    {
        var anna = Desk("anna");
        var bernd = Desk("bernd");
        bernd.List();
        var nr = QuoteBy(anna);
        Equal("anna|anna", Row("SELECT AngelegtVon, GeaendertVon FROM Angebot WHERE Nr = $1", nr));
    }

    void S2()
    {
        var anna = Desk("anna");
        var bernd = Desk("bernd");
        anna.New();
        anna.Customer("Weber Anlagenbau");
        anna.AddLine("DIN912-M6X20", "200");
        bernd.New();
        bernd.Customer("Mueller AG");
        bernd.AddLine("DIN7991-M10X30", "100");
        var saved = anna.Save();
        True(saved.Ok, "saved: " + saved.Message);
        Equal("1007", Row("SELECT KdNr FROM Angebot WHERE Nr = $1", saved.Nr));
        Equal("DIN912-M6X20 200", string.Join("|", Seed.Rows("SELECT ArtNr, Menge FROM Position WHERE AngebotNr = $1 ORDER BY Pos", saved.Nr).Select(r => r[0] + " " + r[1])));
    }

    // ---- what the record lock did

    void L1()
    {
        var anna = Desk("anna");
        var bernd = Desk("bernd");
        Equal("", anna.Open(5));
        Equal("", bernd.Open(5));
        bernd.Discount("10");
        var second = bernd.Save();
        anna.Discount("20");
        var first = anna.Save();
        True(first.Ok != second.Ok, $"exactly one of the two is saved (anna: {first.Ok}, bernd: {second.Ok})");
        var loser = first.Ok ? second : first;
        True(loser.Message != "", "the other one is told");
        Equal(first.Ok ? "20|anna" : "10|bernd", Row("SELECT RabattProzent, GeaendertVon FROM Angebot WHERE Nr = 5"));
    }

    void L2()
    {
        var anna = Desk("anna");
        Equal("", anna.Open(5));
        anna.Leave();
        var bernd = Desk("bernd");
        Equal("", bernd.Open(5));
        var screen = bernd.Look();
        True(screen.CanSave, "saving is offered: " + screen.Hinweis);
        bernd.Discount("10");
        var saved = bernd.Save();
        True(saved.Ok, "saved: " + saved.Message);
        Equal("10|bernd", Row("SELECT RabattProzent, GeaendertVon FROM Angebot WHERE Nr = 5"));
    }

    // ---- what filtering in memory did

    void F1()
    {
        var desk = Desk("anna");
        var list = desk.List("müller");
        Equal("6 von 12 Angeboten", list.Count);
        Equal("MÜLLER & Sohn KG,Müller GmbH", string.Join(",", list.Rows.Select(r => r.Kunde).Distinct().Order(StringComparer.Ordinal)));
        Equal(4, desk.List("KASSEL").Rows.Count);
        Equal("7", string.Join(",", desk.List("7").Rows.Select(r => r.Nr)));
    }

    // ---- helpers

    public static string Row(string sql, params object[] args) =>
        string.Join("|", Seed.Rows(sql, args).Single().Select(v => Convert.ToString(v, CultureInfo.InvariantCulture)));

    public static void Equal(object expected, object actual, string what = null)
    {
        if (!Equals(expected, actual)) throw new CheckFailed($"{what ?? "value"}: expected «{expected}», was «{actual}»");
    }

    public static void Contains(string part, string actual)
    {
        if (actual == null || !actual.Contains(part)) throw new CheckFailed($"expected a text with «{part}», was «{actual}»");
    }

    public static void True(bool condition, string what)
    {
        if (!condition) throw new CheckFailed("not true: " + what);
    }
}

public sealed class CheckFailed(string message) : Exception(message);
