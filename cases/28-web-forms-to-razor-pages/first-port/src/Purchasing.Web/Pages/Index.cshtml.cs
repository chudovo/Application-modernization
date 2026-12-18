using Microsoft.AspNetCore.Mvc.RazorPages;
using Purchasing.Web.Data;

namespace Purchasing.Web.Pages;

public class IndexModel : PageModel
{
    public string Summary { get; private set; } = "";

    public void OnGet()
    {
        Summary = string.Format("{0} Lieferanten, davon {1} gesperrt.", Store.Count(false), Store.Count(true));
    }
}
