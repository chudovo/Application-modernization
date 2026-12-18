using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Localization;
using Purchasing.Web.Data;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();

// Known from the start, see case 08: the old Web.config fixed the culture to de-DE whatever the browser says.
var german = new CultureInfo("de-DE");
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(german);
    options.SupportedCultures = [german];
    options.SupportedUICultures = [german];
    options.RequestCultureProviders.Clear();
});

// Without this line the export answers 500: "No data is available for encoding 1252."
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var app = builder.Build();
app.UseRequestLocalization();
app.UseStaticFiles();
app.MapRazorPages();

if (app.Configuration.GetValue<bool>("TestHooks"))
{
    app.MapPost("/test-hooks/reset", () => { Store.Reset(); return "reset"; });
}

app.Run();
