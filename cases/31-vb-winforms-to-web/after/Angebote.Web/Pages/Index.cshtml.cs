using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Angebote.Web.Pages;

public class IndexModel : PageModel
{
    public string Suche { get; private set; }
    public List<Listenzeile> Zeilen { get; private set; }
    public int Treffer { get; private set; }
    public int Alle { get; private set; }
    public int Seite { get; private set; }
    public int Seiten => (Treffer + Db.Seitenlaenge - 1) / Db.Seitenlaenge;

    public void OnGet(string suche, int seite = 1)
    {
        Suche = suche;
        Seite = Math.Max(1, seite);
        using var db = new Db();
        (Zeilen, Treffer, Alle) = db.Liste(suche, Seite);
    }
}
