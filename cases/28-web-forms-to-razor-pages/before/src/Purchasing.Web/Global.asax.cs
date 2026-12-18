using System;
using System.Configuration;
using System.Web;
using Purchasing.Web.Data;

namespace Purchasing.Web
{
    public class Global : HttpApplication
    {
        protected void Application_BeginRequest(object sender, EventArgs e)
        {
            // Test hook, see Web.config.
            if (ConfigurationManager.AppSettings["TestHooks"] == "true"
                && Request.HttpMethod == "POST"
                && string.Equals(Request.Path, "/test-hooks/reset", StringComparison.OrdinalIgnoreCase))
            {
                Store.Reset();
                Response.ContentType = "text/plain";
                Response.Write("reset");
                CompleteRequest();
            }
        }
    }
}
