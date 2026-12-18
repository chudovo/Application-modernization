using System;
using System.Web.UI;
using System.Web.UI.WebControls;
using Purchasing.Web.Data;

namespace Purchasing.Web
{
    public partial class DefaultPage : Page
    {
        protected Label lblSummary;

        protected void Page_Load(object sender, EventArgs e)
        {
            lblSummary.Text = string.Format("{0} Lieferanten, davon {1} gesperrt.", Store.Count(false), Store.Count(true));
        }
    }
}
