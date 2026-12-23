using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Angebote.ErsterPort.Pages;

// frmHaupt, translated.
public class IndexModel : PageModel
{
    // All quotes. Loaded when the page opens, the search filters in memory.
    static DataTable tabelle;

    public string Suche;                                    // txtSuche
    public List<string[]> Zeilen = new List<string[]>();    // lvAngebote
    public string Anzahl;                                   // lblAnzahl

    public IActionResult OnGet(string suche)
    {
        if (Globals.Benutzer == "") return Redirect("/Anmeldung");
        Suche = suche;
        Laden();
        return Page();
    }

    void Laden()
    {
        tabelle = Daten.Lesen("SELECT a.Nr, a.Datum, k.Name, k.Ort, a.Brutto, a.Status FROM Angebot a, Kunde k " +
                              "WHERE k.KdNr = a.KdNr ORDER BY a.Nr DESC");
        Anzeigen();
    }

    void Anzeigen()
    {
        var suche = (Suche + "").Trim();
        var treffer = 0;
        Zeilen.Clear();
        foreach (DataRow z in tabelle.Rows)
        {
            if (suche == "" || ((string)z["Name"]).Contains(suche) || ((string)z["Ort"]).Contains(suche) || Convert.ToString(z["Nr"]) == suche)
            {
                Zeilen.Add(new[]
                {
                    Convert.ToString(z["Nr"]),
                    Convert.ToDateTime(z["Datum"]).ToShortDateString(),
                    (string)z["Name"],
                    (string)z["Ort"],
                    Convert.ToDouble(z["Brutto"]).ToString("#,##0.00"),
                    (string)z["Status"],
                });
                treffer = treffer + 1;
            }
        }
        Anzahl = treffer + " von " + tabelle.Rows.Count + " Angeboten";
    }
}
