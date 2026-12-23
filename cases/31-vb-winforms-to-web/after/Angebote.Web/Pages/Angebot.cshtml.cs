using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Angebote.Web.Pages;

public class AngebotModel : PageModel
{
    // What the browser sends. Everything a user could type, and therefore everything anybody could send.
    [BindProperty] public int KdNr { get; set; }
    [BindProperty] public string NeuArtNr { get; set; }
    [BindProperty] public string NeuMenge { get; set; }
    [BindProperty] public string Rabatt { get; set; }
    [BindProperty] public string GueltigBis { get; set; }
    [BindProperty] public string Stand { get; set; }
    [BindProperty] public string Bestaetigt { get; set; }
    [BindProperty] public List<long> PosId { get; set; } = [];
    [BindProperty] public List<string> PosArtNr { get; set; } = [];
    [BindProperty] public List<string> PosMenge { get; set; } = [];

    // What the page shows.
    public bool Vorhanden { get; private set; } = true;
    public string Titel { get; private set; } = "Neues Angebot";
    public List<Kunde> Kunden { get; private set; } = [];
    public List<Position> Zeilen { get; private set; } = [];
    public double Netto { get; private set; }
    public double MwSt { get; private set; }
    public double Brutto { get; private set; }
    public string Status { get; private set; } = "neu";
    public string Hinweis { get; private set; }
    public string Meldung { get; private set; }
    public string Frage { get; private set; }
    public bool DarfSpeichern { get; private set; }
    public bool DarfFreigeben { get; private set; }

    string Benutzer => User.Identity.Name;

    // The role is compared the way the desktop application compared it: the table says "Leitung", the code said "LEITUNG".
    bool IstLeitung => Deutsch.Gleich(User.FindFirstValue(ClaimTypes.Role), "Leitung");

    public IActionResult OnGet(int? nr, bool gespeichert = false, bool freigegeben = false)
    {
        using var db = new Db();
        Kopf kopf = null;
        if (nr != null)
        {
            kopf = db.Kopf(nr.Value);
            if (kopf == null) return GibtEsNicht(nr.Value);
            Zeilen = db.Positionen(nr.Value);
            KdNr = kopf.KdNr;
            Rabatt = Deutsch.Zahl(kopf.RabattProzent);
            GueltigBis = Deutsch.Datum(kopf.GueltigBis);
            Stand = Db.Stand(kopf, Zeilen);
            if (gespeichert) Meldung = $"Angebot Nr. {nr} gespeichert.";
            if (freigegeben) Meldung = $"Angebot Nr. {nr} freigegeben.";
        }
        else
        {
            Rabatt = "0";
            GueltigBis = Deutsch.Datum(DateTime.Today.AddDays(30));
        }
        Anzeigen(db, kopf);
        return Page();
    }

    public IActionResult OnPostHinzufuegen(int? nr)
    {
        using var db = new Db();
        var kopf = nr == null ? null : db.Kopf(nr.Value);
        if (nr != null && kopf == null) return GibtEsNicht(nr.Value);
        if (!ZeilenAusFormular(db, nr)) return Abgelehnt(db, kopf, 409, "Das Angebot wurde inzwischen geändert. Bitte neu öffnen.");
        if (Verboten(kopf) is { } grund) return Abgelehnt(db, kopf, grund.Code, grund.Text);

        if (!Deutsch.Ganzzahl(NeuMenge, out var menge)) Meldung = "Bitte eine Menge eingeben.";
        else if (menge <= 0) Meldung = "Die Menge muss größer als 0 sein.";
        else
        {
            // Article numbers were compared without regard to case, and people type them that way.
            var artikel = db.Artikel().FirstOrDefault(a => Deutsch.Gleich(a.ArtNr, (NeuArtNr ?? "").Trim()));
            if (artikel == null) Meldung = $"Artikel {NeuArtNr} nicht gefunden.";
            else
            {
                Zeilen.Add(NeueZeile(artikel, menge));
                NeuArtNr = "";
                NeuMenge = "";
            }
        }
        Anzeigen(db, kopf);
        return Page();
    }

    public IActionResult OnPostSpeichern(int? nr)
    {
        // One transaction from the first read to the last write: the rules are checked against what is stored
        // at the moment of saving, not against what the page showed some minutes ago.
        using var db = new Db(schreiben: true);
        var kopf = nr == null ? null : db.Kopf(nr.Value);
        if (nr != null && kopf == null) return GibtEsNicht(nr.Value);
        if (Verboten(kopf) is { } grund) return Abgelehnt(db, kopf, grund.Code, grund.Text);
        if (!ZeilenAusFormular(db, nr) || (kopf != null && Stand != Db.Stand(kopf, db.Positionen(nr.Value))))
            return Abgelehnt(db, kopf, 409, $"Das Angebot wurde inzwischen von {kopf.GeaendertVon} geändert ({kopf.GeaendertAm}). Bitte neu öffnen.");

        var kunde = db.Kunden().FirstOrDefault(k => k.KdNr == KdNr);
        DateTime gueltigBis = default;
        double prozent = 0;
        var stueck = Zeilen.Sum(z => (long)z.Menge);

        if (kunde == null) Meldung = "Bitte einen Kunden wählen.";
        else if (Zeilen.Count == 0) Meldung = "Das Angebot hat keine Positionen.";
        else if (kunde.Sperrvermerk != "") Meldung = "Kunde gesperrt: " + kunde.Sperrvermerk;
        else if (!Deutsch.Zahl(Rabatt, out prozent)) Meldung = "Rabatt ist keine Zahl.";
        else if (prozent < 0 || prozent > 25) Meldung = "Rabatt nur von 0 bis 25 %.";
        else if (!Deutsch.Datum(GueltigBis, out gueltigBis)) Meldung = "Gültig bis ist kein Datum.";
        // The desktop application failed here with an overflow, and people know the limit by that message.
        else if (stueck > Rechnen.HoechsteStueckzahl) Meldung = "Fehler beim Speichern: mehr als 32.767 Stück in einem Angebot.";

        Anzeigen(db, kopf);
        if (Meldung != null) return Page();

        var bestaetigtVon = "";
        if (kunde.OffenePosten + Brutto > kunde.Kreditlimit)
        {
            if (Bestaetigt != "ja")
            {
                Frage = $"Der Kunde hat offene Posten von {Deutsch.Betrag(kunde.OffenePosten)} EUR bei einem Kreditlimit von " +
                        $"{Deutsch.Betrag(kunde.Kreditlimit)} EUR. Trotzdem speichern?";
                return Page();
            }
            bestaetigtVon = Benutzer;
        }

        var gespeichert = db.Speichern(nr, kunde, gueltigBis, prozent, Netto, MwSt, Brutto, (int)stueck, Zeilen, Benutzer, bestaetigtVon);
        db.Commit();
        return RedirectToPage(new { nr = gespeichert, gespeichert = true });
    }

    public IActionResult OnPostFreigeben(int? nr)
    {
        using var db = new Db(schreiben: true);
        var kopf = nr == null ? null : db.Kopf(nr.Value);
        if (kopf == null) return GibtEsNicht(nr ?? 0);
        ZeilenAusFormular(db, nr);
        // On the desktop the button was disabled for everybody else. A disabled button is not a rule; this is.
        if (!IstLeitung) return Abgelehnt(db, kopf, 403, "Freigeben darf nur die Leitung.");
        if (kopf.GesperrtVon != "") return Abgelehnt(db, kopf, 409, Gesperrt(kopf));
        if (kopf.Status != "offen") return Abgelehnt(db, kopf, 409, "Das Angebot ist bereits freigegeben.");
        db.Freigeben(kopf.Nr, Benutzer);
        db.Commit();
        return RedirectToPage(new { nr = kopf.Nr, freigegeben = true });
    }

    // ---- rules

    static string Gesperrt(Kopf kopf) => $"Wird gerade am Arbeitsplatz von {kopf.GesperrtVon} bearbeitet (seit {kopf.GesperrtAm}). Nur Ansicht.";

    /// <summary>Why this user may not change this quote now, or null.</summary>
    (int Code, string Text)? Verboten(Kopf kopf)
    {
        if (kopf == null) return null;
        // The desktop application marks a quote while a window has it open, and trusts the mark. So does this.
        if (kopf.GesperrtVon != "") return (409, Gesperrt(kopf));
        if (kopf.Status == "freigegeben" && !IstLeitung) return (403, $"Freigegeben von {kopf.FreigegebenVon}. Änderungen nur durch die Leitung.");
        return null;
    }

    /// <summary>
    /// The lines of the form. A line that is stored is taken from the database by its id, with the price it was
    /// quoted at; of a new line the form gives the article and the quantity, and the price is today's.
    /// </summary>
    bool ZeilenAusFormular(Db db, int? nr)
    {
        var gespeichert = nr == null ? [] : db.Positionen(nr.Value);
        var artikel = db.Artikel();
        Zeilen = [];
        for (var i = 0; i < PosId.Count && i < PosArtNr.Count && i < PosMenge.Count; i++)
        {
            if (PosId[i] != 0)
            {
                var alt = gespeichert.FirstOrDefault(p => p.Id == PosId[i]);
                if (alt == null) return false;
                Zeilen.Add(alt);
            }
            else
            {
                var art = artikel.FirstOrDefault(a => a.ArtNr == PosArtNr[i]);
                if (art == null || !int.TryParse(PosMenge[i], out var menge) || menge <= 0) return false;
                Zeilen.Add(NeueZeile(art, menge));
            }
        }
        return true;
    }

    static Position NeueZeile(Artikel artikel, int menge) =>
        new(0, artikel.ArtNr, artikel.Bezeichnung, menge, artikel.PreisPro100, Rechnen.Positionsbetrag(menge, artikel.PreisPro100), Rechnen.Zuschlag(menge, artikel.VE));

    // ---- display

    void Anzeigen(Db db, Kopf kopf)
    {
        Kunden = db.Kunden();
        if (kopf != null)
        {
            Titel = "Angebot " + kopf.Nr;
            Status = kopf.Status;
        }
        var grund = Verboten(kopf);
        Hinweis ??= grund?.Text;
        DarfSpeichern = grund == null;
        DarfFreigeben = kopf != null && IstLeitung && kopf.Status == "offen" && kopf.GesperrtVon == "";

        // In the order the desktop application adds: the amounts are floating-point numbers, and the order is part of the result.
        double summe = 0;
        foreach (var z in Zeilen) summe = summe + z.Betrag + z.Zuschlag;
        Deutsch.Zahl(Rabatt, out var prozent);
        Netto = summe - Rechnen.Rabattbetrag(summe, prozent);
        MwSt = Rechnen.MwSt(Netto);
        Brutto = Netto + MwSt;
    }

    IActionResult Abgelehnt(Db db, Kopf kopf, int code, string text)
    {
        Hinweis = text;
        Anzeigen(db, kopf);
        DarfSpeichern = false;
        DarfFreigeben = false;
        Response.StatusCode = code;
        return Page();
    }

    IActionResult GibtEsNicht(int nr)
    {
        Vorhanden = false;
        Titel = "Angebot";
        Meldung = $"Angebot Nr. {nr} gibt es nicht.";
        Response.StatusCode = 404;
        return Page();
    }
}
