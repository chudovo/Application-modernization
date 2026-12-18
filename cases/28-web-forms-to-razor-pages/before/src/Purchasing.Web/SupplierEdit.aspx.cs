using System;
using System.Globalization;
using System.Web.UI;
using System.Web.UI.WebControls;
using Purchasing.Web.Data;

namespace Purchasing.Web
{
    public partial class SupplierEditPage : Page
    {
        protected Literal litHeading;
        protected Panel pnlToolbar, pnlForm;
        protected Button btnBlock, btnDelete, btnSave, btnCancel;
        protected Label lblMessage, lblError;
        protected TextBox txtNumber, txtName, txtCity, txtEmail, txtPhone, txtLimit, txtIban;
        protected DropDownList ddlCategory, ddlSubcategory, ddlPaymentTerms, ddlRating;

        // Which supplier this form edits, and which version of it was loaded, are kept in view state.
        private int SupplierId
        {
            get { return (int)(ViewState["Id"] ?? 0); }
            set { ViewState["Id"] = value; }
        }

        private int LoadedVersion
        {
            get { return (int)(ViewState["Version"] ?? 0); }
            set { ViewState["Version"] = value; }
        }

        protected void Page_Load(object sender, EventArgs e)
        {
            if (IsPostBack) return;

            foreach (string category in Catalog.Categories) ddlCategory.Items.Add(category);
            foreach (string terms in Catalog.PaymentTerms) ddlPaymentTerms.Items.Add(terms);

            int id;
            int.TryParse(Request.QueryString["id"], NumberStyles.Integer, CultureInfo.InvariantCulture, out id);
            if (id == 0)
            {
                SupplierId = 0;
                litHeading.Text = "Neuer Lieferant";
                pnlToolbar.Visible = false;
                txtNumber.Text = "(wird vergeben)";
                txtLimit.Text = "0,00";
                FillSubcategories(ddlCategory.SelectedValue);
                FillRatings(null, "B");
                return;
            }

            Supplier supplier = Store.Find(id);
            if (supplier == null)
            {
                Session["Message"] = "Der Lieferant wurde nicht gefunden.";
                Response.Redirect("~/Suppliers.aspx");
                return;
            }
            Show(supplier);
        }

        private void Show(Supplier supplier)
        {
            SupplierId = supplier.Id;
            LoadedVersion = supplier.Version;
            litHeading.Text = "Lieferant " + supplier.Number;

            txtNumber.Text = supplier.Number;
            txtName.Text = supplier.Name;
            txtCity.Text = supplier.City;
            txtEmail.Text = supplier.Email;
            txtPhone.Text = supplier.Phone;
            ddlCategory.SelectedValue = supplier.Category;
            FillSubcategories(supplier.Category);
            ddlSubcategory.SelectedValue = supplier.Subcategory;
            ddlPaymentTerms.SelectedValue = supplier.PaymentTerms;
            FillRatings(supplier, supplier.Rating);
            txtLimit.Text = supplier.CreditLimit.ToString("N2");
            txtIban.Text = supplier.Iban;

            // Limit and bank details of a blocked supplier are frozen until it is released.
            txtLimit.Enabled = !supplier.Blocked;
            txtIban.Enabled = !supplier.Blocked;
            btnBlock.Text = supplier.Blocked ? "Entsperren" : "Sperren";
        }

        private void FillSubcategories(string category)
        {
            ddlSubcategory.Items.Clear();
            foreach (string subcategory in Catalog.Subcategories(category)) ddlSubcategory.Items.Add(subcategory);
        }

        // Only the ratings this supplier may be given are offered.
        private void FillRatings(Supplier supplier, string selected)
        {
            ddlRating.Items.Clear();
            foreach (string rating in Catalog.RatingsFor(supplier))
            {
                ddlRating.Items.Add(new ListItem(Catalog.RatingText(rating), rating));
            }
            if (ddlRating.Items.FindByValue(selected) != null) ddlRating.SelectedValue = selected;
        }

        protected void ddlCategory_SelectedIndexChanged(object sender, EventArgs e)
        {
            FillSubcategories(ddlCategory.SelectedValue);
        }

        protected void btnSave_Click(object sender, EventArgs e)
        {
            if (!Page.IsValid) return;

            Supplier supplier;
            if (SupplierId == 0)
            {
                supplier = new Supplier();
            }
            else
            {
                supplier = Store.Find(SupplierId);
                if (supplier == null || supplier.Version != LoadedVersion)
                {
                    lblError.Text = "Der Lieferant wurde inzwischen von jemand anderem geändert. Bitte öffnen Sie ihn erneut.";
                    return;
                }
            }

            supplier.Name = txtName.Text.Trim();
            supplier.City = txtCity.Text.Trim();
            supplier.Email = txtEmail.Text.Trim();
            supplier.Phone = txtPhone.Text.Trim();
            supplier.Category = ddlCategory.SelectedValue;
            supplier.Subcategory = ddlSubcategory.SelectedValue;
            supplier.PaymentTerms = ddlPaymentTerms.SelectedValue;
            supplier.Rating = ddlRating.SelectedValue;
            supplier.CreditLimit = decimal.Parse(txtLimit.Text, NumberStyles.Currency, CultureInfo.CurrentCulture);
            supplier.Iban = txtIban.Text.Trim();

            if (SupplierId == 0)
            {
                supplier = Store.Insert(supplier);
                Session["Message"] = "Lieferant " + supplier.Number + " angelegt.";
            }
            else
            {
                if (!Store.Update(supplier, LoadedVersion))
                {
                    lblError.Text = "Der Lieferant wurde inzwischen von jemand anderem geändert. Bitte öffnen Sie ihn erneut.";
                    return;
                }
                Session["Message"] = "Lieferant " + supplier.Number + " gespeichert.";
            }
            Response.Redirect("~/Suppliers.aspx");
        }

        protected void btnBlock_Click(object sender, EventArgs e)
        {
            Supplier supplier = Store.ToggleBlocked(SupplierId);
            if (supplier == null)
            {
                Response.Redirect("~/Suppliers.aspx");
                return;
            }
            lblMessage.Text = "Lieferant " + supplier.Number + (supplier.Blocked ? " gesperrt." : " entsperrt.");
            Show(supplier);
        }

        protected void btnDelete_Click(object sender, EventArgs e)
        {
            Supplier supplier = Store.Find(SupplierId);
            Store.Delete(SupplierId);
            if (supplier != null) Session["Message"] = "Lieferant " + supplier.Number + " gelöscht.";
            Response.Redirect("~/Suppliers.aspx");
        }

        protected void btnCancel_Click(object sender, EventArgs e)
        {
            Response.Redirect("~/Suppliers.aspx");
        }
    }
}
