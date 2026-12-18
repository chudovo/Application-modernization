using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Web.UI;
using System.Web.UI.WebControls;
using Purchasing.Web.Data;

namespace Purchasing.Web
{
    public partial class SuppliersPage : Page
    {
        protected Button btnNew, btnExport, btnSearch, btnReset;
        protected Label lblMessage, lblCount;
        protected TextBox txtSearch;
        protected DropDownList ddlCategory;
        protected GridView grid;

        // What the list currently shows lives in view state: the filter that was applied, the column and the direction.
        // The page number lives in the grid's own control state. All of it travels in the hidden field __VIEWSTATE.
        private string AppliedSearch
        {
            get { return (string)ViewState["Search"] ?? ""; }
            set { ViewState["Search"] = value; }
        }

        private string AppliedCategory
        {
            get { return (string)ViewState["Category"] ?? ""; }
            set { ViewState["Category"] = value; }
        }

        private string SortExpression
        {
            get { return (string)ViewState["SortExpression"] ?? "Number"; }
            set { ViewState["SortExpression"] = value; }
        }

        private bool SortDescending
        {
            get { return (bool)(ViewState["SortDescending"] ?? false); }
            set { ViewState["SortDescending"] = value; }
        }

        protected void Page_Load(object sender, EventArgs e)
        {
            if (!IsPostBack)
            {
                ddlCategory.Items.Add(new ListItem("(alle)", ""));
                foreach (string category in Catalog.Categories) ddlCategory.Items.Add(category);

                if (Session["Message"] != null)
                {
                    lblMessage.Text = (string)Session["Message"];
                    Session.Remove("Message");
                }
                BindGrid();
            }
        }

        private List<Supplier> CurrentRows()
        {
            return Store.Search(AppliedSearch, AppliedCategory, SortExpression, SortDescending);
        }

        private void BindGrid()
        {
            List<Supplier> rows = CurrentRows();
            lblCount.Text = rows.Count + " Lieferanten";
            grid.DataSource = rows;
            grid.DataBind();
        }

        private void ApplyFilter()
        {
            AppliedSearch = txtSearch.Text.Trim();
            AppliedCategory = ddlCategory.SelectedValue;
            grid.PageIndex = 0;
            BindGrid();
        }

        protected void btnSearch_Click(object sender, EventArgs e)
        {
            ApplyFilter();
        }

        protected void ddlCategory_SelectedIndexChanged(object sender, EventArgs e)
        {
            ApplyFilter();
        }

        protected void btnReset_Click(object sender, EventArgs e)
        {
            txtSearch.Text = "";
            ddlCategory.SelectedIndex = 0;
            ApplyFilter();
        }

        protected void grid_PageIndexChanging(object sender, GridViewPageEventArgs e)
        {
            grid.PageIndex = e.NewPageIndex;
            BindGrid();
        }

        protected void grid_Sorting(object sender, GridViewSortEventArgs e)
        {
            if (SortExpression == e.SortExpression)
            {
                SortDescending = !SortDescending;
            }
            else
            {
                SortExpression = e.SortExpression;
                SortDescending = false;
            }
            grid.PageIndex = 0;
            BindGrid();
        }

        protected void grid_RowCommand(object sender, GridViewCommandEventArgs e)
        {
            if (e.CommandName != "Toggle") return;
            Supplier supplier = Store.ToggleBlocked(int.Parse((string)e.CommandArgument, CultureInfo.InvariantCulture));
            if (supplier != null)
            {
                lblMessage.Text = "Lieferant " + supplier.Number + (supplier.Blocked ? " gesperrt." : " entsperrt.");
            }
            BindGrid();
        }

        protected void btnNew_Click(object sender, EventArgs e)
        {
            Response.Redirect("~/SupplierEdit.aspx");
        }

        // The export the purchasing department opens in Excel: what the list shows, all pages.
        protected void btnExport_Click(object sender, EventArgs e)
        {
            var csv = new StringBuilder();
            csv.AppendLine("Nummer;Name;Ort;Warengruppe;Untergruppe;Zahlungsziel;Bestelllimit;Gesperrt;Geändert");
            foreach (Supplier s in CurrentRows())
            {
                csv.AppendLine(string.Join(";", new[]
                {
                    s.Number, Quote(s.Name), Quote(s.City), s.Category, s.Subcategory, s.PaymentTerms,
                    string.Format("{0:C}", s.CreditLimit), s.Blocked ? "Ja" : "Nein", string.Format("{0:d}", s.Changed)
                }));
            }

            Response.Clear();
            Response.ContentType = "text/csv";
            Response.ContentEncoding = Encoding.GetEncoding(1252);
            Response.AddHeader("Content-Disposition", "attachment; filename=lieferanten.csv");
            Response.Write(csv.ToString());
            Response.End();
        }

        private static string Quote(string value)
        {
            return value.IndexOf(';') >= 0 || value.IndexOf('"') >= 0 ? "\"" + value.Replace("\"", "\"\"") + "\"" : value;
        }
    }
}
