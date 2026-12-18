using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Purchasing.Web.Data;

namespace Purchasing.Web.Pages.Suppliers;

public class IndexModel : PageModel
{
    private const int PageSize = 10;

    // What was in view state is now in the address: filter, column, direction, page.
    [BindProperty(SupportsGet = true)] public string? Search { get; set; }
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }
    [BindProperty(SupportsGet = true)] public string Sort { get; set; } = "Number";
    [BindProperty(SupportsGet = true)] public bool Desc { get; set; }
    [BindProperty(SupportsGet = true)] public int P { get; set; } = 1;

    public List<Supplier> Rows { get; private set; } = [];
    public int Total { get; private set; }
    public int PageCount { get; private set; }

    public void OnGet()
    {
        var rows = CurrentRows();
        Total = rows.Count;
        PageCount = (Total + PageSize - 1) / PageSize;
        Rows = rows.Skip((P - 1) * PageSize).Take(PageSize).ToList();
    }

    private List<Supplier> CurrentRows() => Store.Search((Search ?? "").Trim(), Category ?? "", Sort, Desc);

    public Dictionary<string, string> SortRoute(string column) => Route(column, Sort == column && !Desc, 1);

    public Dictionary<string, string> PageRoute(int number) => Route(Sort, Desc, number);

    private Dictionary<string, string> Route(string sort, bool desc, int page) => new()
    {
        ["search"] = Search ?? "",
        ["category"] = Category ?? "",
        ["sort"] = sort,
        ["desc"] = desc.ToString(),
        ["p"] = page.ToString(CultureInfo.InvariantCulture),
    };

    public IActionResult OnPostToggle(int id)
    {
        var supplier = Store.ToggleBlocked(id);
        if (supplier != null)
        {
            TempData["Message"] = "Lieferant " + supplier.Number + (supplier.Blocked ? " gesperrt." : " entsperrt.");
        }
        return RedirectToPage();
    }

    // The export the purchasing department opens in Excel: what the list shows, all pages.
    public IActionResult OnGetExport()
    {
        var csv = new StringBuilder();
        csv.AppendLine("Nummer;Name;Ort;Warengruppe;Untergruppe;Zahlungsziel;Bestelllimit;Gesperrt;Geändert");
        foreach (var s in CurrentRows())
        {
            csv.AppendLine(string.Join(";",
                s.Number, Quote(s.Name), Quote(s.City), s.Category, s.Subcategory, s.PaymentTerms,
                string.Format("{0:C}", s.CreditLimit), s.Blocked ? "Ja" : "Nein", string.Format("{0:d}", s.Changed)));
        }
        return File(Encoding.GetEncoding(1252).GetBytes(csv.ToString()), "text/csv", "lieferanten.csv");
    }

    private static string Quote(string value) =>
        value.Contains(';') || value.Contains('"') ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
}
