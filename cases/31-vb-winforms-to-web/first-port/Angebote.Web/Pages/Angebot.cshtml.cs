using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Angebote.ErsterPort.Pages;

// frmAngebot, translated: Form_Load became OnGet, each button's Click a handler of the page.
public class AngebotModel : PageModel
{
    // The fields of the form. A page model is created anew for every request and the form was not,
    // so they are static: otherwise the lines are gone after the next click.
    static int nr;
    static string status = "offen";
    static DataTable kunden;
    static DataTable artikel;
    static DataTable positionen = NeuePositionen();
    static bool gesperrtVonMir = false;

    static double netto;
    static double steuer;
    static double brutto;

    // What the controls of the form showed and whether they were enabled.
    static string titel = "";
    static string hinweis = "";
    static bool speichernEnabled = true;
    static bool hinzufuegenEnabled = true;
    static bool freigebenEnabled = false;
    static bool vorhanden = true;

    [BindProperty] public int KdNr { get; set; }              // cboKunde
    [BindProperty] public string NeuArtNr { get; set; }       // txtArtNr
    [BindProperty] public string NeuMenge { get; set; }       // txtMenge
    [BindProperty] public string Rabatt { get; set; }         // txtRabatt
    [BindProperty] public string GueltigBis { get; set; }     // txtGueltigBis
    public string Meldung;

    public string Titel => titel;
    public string Hinweis => hinweis;
    public string Status => nr == 0 ? "neu" : status;
    public bool Vorhanden => vorhanden;
    public bool SpeichernEnabled => speichernEnabled;
    public bool HinzufuegenEnabled => hinzufuegenEnabled;
    public bool FreigebenEnabled => freigebenEnabled;
    public DataTable Kunden => kunden;
    public DataTable Positionen => positionen;
    public string Netto => netto.ToString("#,##0.00");
    public string MwSt => steuer.ToString("#,##0.00");
    public string Brutto => brutto.ToString("#,##0.00");

    static DataTable NeuePositionen()
    {
        var t = new DataTable();
        t.Columns.Add("ArtNr"); t.Columns.Add("Bezeichnung");
        t.Columns.Add("Menge", typeof(object)); t.Columns.Add("Einzelpreis", typeof(object));
        t.Columns.Add("Betrag", typeof(object)); t.Columns.Add("Zuschlag", typeof(object));
        return t;
    }

    public IActionResult OnGet(int? id)
    {
        if (Globals.Benutzer == "") return Redirect("/Anmeldung");
        // btnOeffnen_Click of the list looked whether the quote exists before it opened the form.
        if (id != null && Daten.Lesen("SELECT Nr FROM Angebot WHERE Nr = " + id).Rows.Count == 0)
        {
            Meldung = "Angebot Nr. " + id + " gibt es nicht.";
            titel = "Angebot";
            vorhanden = false;
            return Page();
        }
        Globals.AktAngebotNr = id ?? 0;
        Form_Load();
        return Page();
    }

    void Form_Load()
    {
        nr = Globals.AktAngebotNr;
        status = "offen";
        hinweis = "";
        speichernEnabled = true;
        hinzufuegenEnabled = true;
        gesperrtVonMir = false;
        vorhanden = true;
        positionen = NeuePositionen();
        kunden = Daten.Lesen("SELECT * FROM Kunde ORDER BY Name");
        artikel = Daten.Lesen("SELECT * FROM Artikel");

        if (nr == 0)
        {
            titel = "Neues Angebot";
            Rabatt = "0";
            GueltigBis = DateTime.Today.AddDays(30).ToShortDateString();
        }
        else
        {
            DataRow a = Daten.Lesen("SELECT * FROM Angebot WHERE Nr = " + nr).Rows[0];
            titel = "Angebot " + nr;
            KdNr = Convert.ToInt32(a["KdNr"]);
            Rabatt = Convert.ToString(a["RabattProzent"]);
            GueltigBis = Convert.ToDateTime(a["GueltigBis"]).ToShortDateString();
            status = (string)a["Status"];

            var p = Daten.Lesen("SELECT p.ArtNr, r.Bezeichnung, p.Menge, p.Einzelpreis, p.Betrag, p.Zuschlag FROM Position p, Artikel r " +
                                "WHERE r.ArtNr = p.ArtNr AND p.AngebotNr = " + nr + " ORDER BY p.Pos");
            foreach (DataRow z in p.Rows)
                positionen.Rows.Add(z["ArtNr"], z["Bezeichnung"], z["Menge"], z["Einzelpreis"], z["Betrag"], z["Zuschlag"]);

            // Record lock: whoever has the quote open is in the table.
            string sperre = a["GesperrtVon"] + "";
            if (sperre != "" && sperre != Globals.Benutzer)
            {
                hinweis = "Wird gerade von " + sperre + " bearbeitet (seit " + a["GesperrtAm"] + "). Nur Ansicht.";
                speichernEnabled = false;
                hinzufuegenEnabled = false;
            }
            else
            {
                Daten.Ausfuehren("UPDATE Angebot SET GesperrtVon = " + Daten.SqlText(Globals.Benutzer) + ", GesperrtAm = " +
                                 Daten.SqlText(DateTime.Now.ToString("dd.MM.yyyy HH:mm")) + " WHERE Nr = " + nr);
                gesperrtVonMir = true;
            }

            if (status == "freigegeben" && !Globals.IstLeitung())
            {
                hinweis = "Freigegeben von " + a["FreigegebenVon"] + ". Änderungen nur durch die Leitung.";
                speichernEnabled = false;
                hinzufuegenEnabled = false;
            }
        }

        freigebenEnabled = Globals.IstLeitung() && nr != 0 && status == "offen" && gesperrtVonMir;
        Berechnen();
    }

    void Berechnen()
    {
        double summe = 0;
        foreach (DataRow p in positionen.Rows)
            summe = summe + Convert.ToDouble(p["Betrag"]) + Convert.ToDouble(p["Zuschlag"]);
        double prozent = 0;
        if (double.TryParse(Rabatt, out var zahl)) prozent = zahl;
        netto = summe - Rechnen.Rabattbetrag(summe, prozent);
        steuer = Rechnen.MwSt(netto);
        brutto = netto + steuer;
    }

    public IActionResult OnPostHinzufuegen()
    {
        btnHinzufuegen_Click();
        return Page();
    }

    void btnHinzufuegen_Click()
    {
        Berechnen();
        if (!double.TryParse(NeuMenge, out _))
        {
            Meldung = "Bitte eine Menge eingeben.";
            return;
        }
        int menge = (int)double.Parse(NeuMenge);
        if (menge <= 0)
        {
            Meldung = "Die Menge muss größer als 0 sein.";
            return;
        }
        DataRow gefunden = null;
        foreach (DataRow art in artikel.Rows)
        {
            if ((string)art["ArtNr"] == (NeuArtNr + "").Trim())
            {
                gefunden = art;
                break;
            }
        }
        if (gefunden == null)
        {
            Meldung = "Artikel " + NeuArtNr + " nicht gefunden.";
            return;
        }
        double preis = Convert.ToDouble(gefunden["PreisPro100"]);
        int ve = Convert.ToInt32(gefunden["VE"]);
        positionen.Rows.Add(gefunden["ArtNr"], gefunden["Bezeichnung"], menge, preis, Rechnen.Positionsbetrag(menge, preis), Rechnen.Zuschlag(menge, ve));
        NeuArtNr = "";
        NeuMenge = "";
        Berechnen();
    }

    public IActionResult OnPostSpeichern()
    {
        btnSpeichern_Click();
        return Page();
    }

    void btnSpeichern_Click()
    {
        try
        {
            Berechnen();
            DataRow kunde = null;
            foreach (DataRow k in kunden.Rows)
                if (Convert.ToInt32(k["KdNr"]) == KdNr) kunde = k;
            if (kunde == null)
            {
                Meldung = "Bitte einen Kunden wählen.";
                return;
            }
            if (positionen.Rows.Count == 0)
            {
                Meldung = "Das Angebot hat keine Positionen.";
                return;
            }
            string vermerk = null;
            if (!(kunde["Sperrvermerk"] is DBNull)) vermerk = (string)kunde["Sperrvermerk"];
            if (vermerk != "")
            {
                Meldung = "Kunde gesperrt: " + vermerk;
                return;
            }
            if (!double.TryParse(Rabatt, out _))
            {
                Meldung = "Rabatt ist keine Zahl.";
                return;
            }
            double prozent = double.Parse(Rabatt);
            if (prozent < 0 | prozent > 25)
            {
                Meldung = "Rabatt nur von 0 bis 25 %.";
                return;
            }
            if (!DateTime.TryParse(GueltigBis, out _))
            {
                Meldung = "Gültig bis ist kein Datum.";
                return;
            }
            DateTime gueltigBis = DateTime.Parse(GueltigBis);

            short stueck = 0;
            foreach (DataRow p in positionen.Rows)
                stueck += (short)Convert.ToInt32(p["Menge"]);

            Berechnen();

            string bestaetigt = "";
            if (Convert.ToDouble(kunde["OffenePosten"]) + brutto > Convert.ToDouble(kunde["Kreditlimit"]))
            {
                // TODO: MsgBox "... Trotzdem speichern?" - there is no message box on a server.
                // if (!Dialoge.Frage(...)) return;
                // bestaetigt = Globals.Benutzer;
            }

            string jetzt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            if (nr == 0)
            {
                nr = (int)Daten.Ausfuehren("INSERT INTO Angebot (KdNr, Datum, GueltigBis, RabattProzent, Netto, MwSt, Brutto, Stueck, Status, " +
                                "AngelegtVon, GeaendertVon, GeaendertAm, FreigegebenVon, LimitBestaetigtVon, GesperrtVon, GesperrtAm) VALUES (" +
                                kunde["KdNr"] + ", " + Daten.SqlText(DateTime.Today.ToString("yyyy-MM-dd")) + ", " + Daten.SqlText(gueltigBis.ToString("yyyy-MM-dd")) + ", " +
                                Daten.SqlZahl(prozent) + ", " + Daten.SqlZahl(netto) + ", " + Daten.SqlZahl(steuer) + ", " + Daten.SqlZahl(brutto) + ", " + stueck + ", 'offen', " +
                                Daten.SqlText(Globals.Benutzer) + ", " + Daten.SqlText(Globals.Benutzer) + ", " + Daten.SqlText(jetzt) + ", '', " + Daten.SqlText(bestaetigt) + ", " +
                                Daten.SqlText(Globals.Benutzer) + ", " + Daten.SqlText(DateTime.Now.ToString("dd.MM.yyyy HH:mm")) + ")");
                gesperrtVonMir = true;
                status = "offen";
            }
            else
            {
                Daten.Ausfuehren("UPDATE Angebot SET KdNr = " + kunde["KdNr"] + ", GueltigBis = " + Daten.SqlText(gueltigBis.ToString("yyyy-MM-dd")) +
                           ", RabattProzent = " + Daten.SqlZahl(prozent) + ", Netto = " + Daten.SqlZahl(netto) + ", MwSt = " + Daten.SqlZahl(steuer) +
                           ", Brutto = " + Daten.SqlZahl(brutto) + ", Stueck = " + stueck + ", GeaendertVon = " + Daten.SqlText(Globals.Benutzer) +
                           ", GeaendertAm = " + Daten.SqlText(jetzt) + ", LimitBestaetigtVon = " + Daten.SqlText(bestaetigt) + " WHERE Nr = " + nr);
                Daten.Ausfuehren("DELETE FROM Position WHERE AngebotNr = " + nr);
            }
            int pos = 0;
            foreach (DataRow p in positionen.Rows)
            {
                pos = pos + 1;
                Daten.Ausfuehren("INSERT INTO Position (AngebotNr, Pos, ArtNr, Menge, Einzelpreis, Betrag, Zuschlag) VALUES (" + nr + ", " + pos + ", " +
                           Daten.SqlText((string)p["ArtNr"]) + ", " + p["Menge"] + ", " + Daten.SqlZahl(Convert.ToDouble(p["Einzelpreis"])) + ", " +
                           Daten.SqlZahl(Convert.ToDouble(p["Betrag"])) + ", " + Daten.SqlZahl(Convert.ToDouble(p["Zuschlag"])) + ")");
            }
            titel = "Angebot " + nr;
            freigebenEnabled = Globals.IstLeitung() && status == "offen";
            Meldung = "Angebot Nr. " + nr + " gespeichert.";
        }
        catch (Exception ex)
        {
            Meldung = "Fehler beim Speichern: " + ex.Message;
        }
    }

    public IActionResult OnPostFreigeben()
    {
        btnFreigeben_Click();
        return Page();
    }

    void btnFreigeben_Click()
    {
        Berechnen();
        Daten.Ausfuehren("UPDATE Angebot SET Status = 'freigegeben', FreigegebenVon = " + Daten.SqlText(Globals.Benutzer) + " WHERE Nr = " + nr);
        status = "freigegeben";
        freigebenEnabled = false;
        Meldung = "Angebot Nr. " + nr + " freigegeben.";
    }

    // frmAngebot_FormClosed released the lock. A page is not closed, it is just not asked for again:
    // there is no event to translate.
}
