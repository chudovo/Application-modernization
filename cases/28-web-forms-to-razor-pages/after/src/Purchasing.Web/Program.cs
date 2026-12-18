using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Localization;
using Purchasing.Web.Data;
using Purchasing.Web.Infrastructure;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddRazorPages();

// The old Web.config fixed the culture to de-DE whatever the browser says (see case 08).
var german = new CultureInfo("de-DE");
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(german);
    options.SupportedCultures = [german];
    options.SupportedUICultures = [german];
    options.RequestCultureProviders.Clear();
});

// The export is written in Windows-1252. Without this line Encoding.GetEncoding(1252) throws on .NET.
Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

var app = builder.Build();
app.UseOldAddresses();
app.UseRequestLocalization();
app.UseStaticFiles();
app.MapRazorPages();

if (app.Configuration.GetValue<bool>("TestHooks"))
{
    app.MapPost("/test-hooks/reset", () => { Store.Reset(); return "reset"; });
}

app.Run();
