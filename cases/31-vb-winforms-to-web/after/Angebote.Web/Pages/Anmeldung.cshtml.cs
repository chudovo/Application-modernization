using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace Angebote.Web.Pages;

public class AnmeldungModel : PageModel
{
    [BindProperty] public string Benutzer { get; set; }
    public string Meldung { get; private set; }

    public void OnGet()
    {
    }

    // The desktop application asked for a name and nothing else, and so does this page: the case is not about
    // sign-in. What it is about: who is signed in belongs to the browser that signed in, in its cookie,
    // and not to the program.
    public async Task<IActionResult> OnPostAsync()
    {
        using var db = new Db();
        var gefunden = db.Benutzer(Benutzer);
        if (gefunden == null)
        {
            Meldung = "Benutzer " + Benutzer + " ist nicht bekannt.";
            return Page();
        }
        var identity = new ClaimsIdentity(
            [new Claim(ClaimTypes.Name, gefunden.Value.Name), new Claim(ClaimTypes.Role, gefunden.Value.Rolle)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        await HttpContext.SignInAsync(new ClaimsPrincipal(identity));
        return Redirect("/");
    }
}
