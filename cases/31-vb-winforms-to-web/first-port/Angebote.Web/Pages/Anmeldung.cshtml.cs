using System.Data;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Angebote.ErsterPort.Pages;

// frmAnmeldung, translated.
public class AnmeldungModel : PageModel
{
    [BindProperty] public string Benutzer { get; set; }       // txtBenutzer
    public string Meldung;

    public void OnGet()
    {
    }

    // btnOK_Click
    public IActionResult OnPost()
    {
        var t = Daten.Lesen("SELECT Name, Rolle FROM Benutzer");
        foreach (DataRow z in t.Rows)
        {
            if ((string)z["Name"] == (Benutzer + "").Trim())
            {
                Globals.Benutzer = (string)z["Name"];
                Globals.Rolle = (string)z["Rolle"];
                return Redirect("/");
            }
        }
        Meldung = "Benutzer " + Benutzer + " ist nicht bekannt.";
        return Page();
    }
}
