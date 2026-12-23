using static Checks;

// The months in which some people still use the desktop application and others already use the web application,
// on the same database. Six checks with one of each.
public static class SideBySide
{
    public static int Run(Func<IDesk> desktop, Func<IDesk> web)
    {
        var checks = new (string Id, string Title, Action<IDesk, IDesk> Run)[]
        {
            ("P1", "A quote open on a workplace cannot be saved from the browser", P1),
            ("P2", "A page loaded before a workplace changed the quote cannot overwrite the change", P2),
            ("P3", "What the browser saved is what the workplace opens, and it can save again", P3),
            ("P4", "The same input stores the same numbers, whichever application took it", P4),
            ("P5", "A quote created in the browser shows in the list of the workplace with the same amounts", P5),
            ("P6", "Known difference: a discount typed as 1.5 is 15 % on the workplace and refused in the browser", P6),
        };
        var failed = 0;
        foreach (var (id, title, run) in checks)
        {
            Seed.Reset();
            string problem = null;
            var desk = desktop();
            var browser = web();
            try { run(desk, browser); }
            catch (Exception e) { problem = (e is CheckFailed ? "" : e.GetType().Name + ": ") + e.Message; }
            finally { desk.Dispose(); browser.Dispose(); }
            if (problem != null) failed++;
            Console.WriteLine($"{(problem == null ? "PASS" : "FAIL")}  {id}  {title}{(problem == null ? "" : "\n          " + problem)}");
        }
        Console.WriteLine($"\nside by side: {checks.Length - failed} of {checks.Length} checks passed");
        return failed == 0 ? 0 : 1;
    }

    static void P1(IDesk desk, IDesk browser)
    {
        Equal("", desk.Login("anna"));
        Equal("", browser.Login("bernd"));
        desk.Open(5);
        Equal("", browser.Open(5));
        var screen = browser.Look();
        True(!screen.CanSave, "saving is not offered");
        Contains("anna", screen.Hinweis);
        browser.Discount("20");
        var saved = browser.Save();
        True(!saved.Ok, "not saved");
        Contains("anna", saved.Message);
        Equal("0|anna", Row("SELECT RabattProzent, GeaendertVon FROM Angebot WHERE Nr = 5"));
    }

    static void P2(IDesk desk, IDesk browser)
    {
        Equal("", desk.Login("anna"));
        Equal("", browser.Login("bernd"));
        Equal("", browser.Open(5));
        desk.Open(5);
        desk.Discount("10");
        True(desk.Save().Ok, "the workplace saves");
        desk.Leave();
        browser.Discount("20");
        var saved = browser.Save();
        True(!saved.Ok, "the browser does not");
        Contains("inzwischen", saved.Message);
        Equal("10|anna", Row("SELECT RabattProzent, GeaendertVon FROM Angebot WHERE Nr = 5"));
    }

    static void P3(IDesk desk, IDesk browser)
    {
        Equal("", desk.Login("anna"));
        Equal("", browser.Login("bernd"));
        Equal("", browser.Open(5));
        browser.Discount("12,5");
        browser.AddLine("DIN933-M8X40", "70");
        True(browser.Save().Ok, "the browser saves");
        desk.Open(5);
        var screen = desk.Look();
        Equal("12,5", screen.Rabatt);
        Equal(3, screen.Lines.Count);
        Equal("5,92|0,00", screen.Lines[2].Betrag + "|" + screen.Lines[2].Zuschlag);
        True(screen.CanSave, "the workplace may save: " + screen.Hinweis);
        desk.Discount("5");
        True(desk.Save().Ok, "the workplace saves");
        Equal("5|anna", Row("SELECT RabattProzent, GeaendertVon FROM Angebot WHERE Nr = 5"));
    }

    static void P4(IDesk desk, IDesk browser)
    {
        int Create(IDesk on)
        {
            Equal("", on.Login("anna"));
            on.New();
            on.Customer("Müller GmbH");
            foreach (var (artNr, menge) in new[] { ("DIN933-M8X40", "70"), ("DIN933-M8X40", "30"), ("din934-m8", "250"), ("DIN125-A8", "150"), ("ANKER-M12", "7"), ("DIN7991-M10X30", "25") })
                Equal("", on.AddLine(artNr, menge));
            on.Discount("7,5");
            on.ValidUntil("3.4.2027");
            var saved = on.Save();
            True(saved.Ok, "saved: " + saved.Message);
            on.Leave();
            return saved.Nr;
        }
        string Stored(int nr) =>
            Row("SELECT KdNr, Datum, GueltigBis, RabattProzent, Netto, MwSt, Brutto, Stueck, Status, AngelegtVon, GeaendertVon, FreigegebenVon, LimitBestaetigtVon FROM Angebot WHERE Nr = $1", nr)
            + " / " + string.Join(" / ", Seed.Rows("SELECT Pos, ArtNr, Menge, Einzelpreis, Betrag, Zuschlag FROM Position WHERE AngebotNr = $1 ORDER BY Pos", nr)
                .Select(r => string.Join("|", r.Select(v => v is double d ? d.ToString("R", System.Globalization.CultureInfo.InvariantCulture) : v.ToString()))));
        var first = Stored(Create(desk));
        var second = Stored(Create(browser));
        Console.WriteLine("          stored: " + first);
        Equal(first, second);
    }

    static void P5(IDesk desk, IDesk browser)
    {
        Equal("", browser.Login("bernd"));
        browser.New();
        browser.Customer("Weber Anlagenbau");
        browser.AddLine("ANKER-M12", "2500");
        browser.AddLine("DIN933-M8X40", "70");
        var saved = browser.Save();
        True(saved.Ok, "saved: " + saved.Message);
        var inBrowser = browser.Look();
        Equal("", desk.Login("anna"));
        Equal("Weber Anlagenbau|" + inBrowser.Brutto, desk.List().Rows[0].Kunde + "|" + desk.List().Rows[0].Brutto);
        desk.Open(saved.Nr);
        var onDesk = desk.Look();
        Equal($"{inBrowser.Netto}|{inBrowser.MwSt}|{inBrowser.Brutto}|{inBrowser.GueltigBis}", $"{onDesk.Netto}|{onDesk.MwSt}|{onDesk.Brutto}|{onDesk.GueltigBis}");
        Equal(string.Join(";", inBrowser.Lines), string.Join(";", onDesk.Lines));
    }

    static void P6(IDesk desk, IDesk browser)
    {
        Equal("", desk.Login("anna"));
        desk.New();
        desk.Customer("Weber Anlagenbau");
        desk.AddLine("ANKER-M12", "100");
        desk.Discount("1.5");
        var onDesk = desk.Save();
        True(onDesk.Ok, "the workplace saves");
        Equal("15", Row("SELECT RabattProzent FROM Angebot WHERE Nr = $1", onDesk.Nr));

        Equal("", browser.Login("anna"));
        browser.New();
        browser.Customer("Weber Anlagenbau");
        browser.AddLine("ANKER-M12", "100");
        browser.Discount("1.5");
        var inBrowser = browser.Save();
        True(!inBrowser.Ok, "the browser does not");
        Contains("keine Zahl", inBrowser.Message);
    }
}
