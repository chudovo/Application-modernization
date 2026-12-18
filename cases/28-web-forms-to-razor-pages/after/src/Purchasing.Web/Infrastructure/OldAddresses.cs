namespace Purchasing.Web.Infrastructure;

/// <summary>
/// The addresses of the Web Forms application are in bookmarks, in e-mails and on desktops. Each one answers with
/// a permanent redirect to the page that replaced it. IIS did not care about letter case, so this does not either.
/// </summary>
public static class OldAddresses
{
    public static IApplicationBuilder UseOldAddresses(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var path = context.Request.Path.Value ?? "";
        if (path.EndsWith(".aspx", StringComparison.OrdinalIgnoreCase))
        {
            var target = path.ToLowerInvariant() switch
            {
                "/default.aspx" => "/",
                "/suppliers.aspx" => "/Suppliers",
                "/supplieredit.aspx" => int.TryParse(context.Request.Query["id"], out var id) && id > 0
                    ? "/Suppliers/Edit/" + id
                    : "/Suppliers/Edit",
                _ => null,
            };
            if (target != null)
            {
                context.Response.Redirect(target, permanent: true);
                return;
            }
        }
        await next();
    });
}
