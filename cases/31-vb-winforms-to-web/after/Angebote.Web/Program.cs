using Angebote.Web;
using Microsoft.AspNetCore.Authentication.Cookies;

var builder = WebApplication.CreateBuilder(args);

// Every page needs a signed-in user. On a workplace that was whoever had started the program.
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToPage("/Anmeldung");
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options => options.LoginPath = "/Anmeldung");

var app = builder.Build();

// The workplaces had German regional settings and the program never said so. The server says so:
// requests run with de-DE whatever the machine or the browser is set to. Parsing and formatting
// in Deutsch.cs name the culture as well and do not depend on this line.
app.UseRequestLocalization(new RequestLocalizationOptions()
    .SetDefaultCulture("de-DE").AddSupportedCultures("de-DE").AddSupportedUICultures("de-DE"));

app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
app.Run();
