<%@ Page Title="Lieferant" Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="SupplierEdit.aspx.cs" Inherits="Purchasing.Web.SupplierEditPage" %>
<asp:Content ContentPlaceHolderID="Main" runat="server">
    <h1><asp:Literal ID="litHeading" runat="server" /></h1>
    <asp:Panel ID="pnlToolbar" runat="server" CssClass="toolbar">
        <asp:Button ID="btnBlock" runat="server" Text="Sperren" OnClick="btnBlock_Click" CausesValidation="false" />
        <asp:Button ID="btnDelete" runat="server" Text="Löschen" OnClick="btnDelete_Click" CausesValidation="false"
            OnClientClick="return confirm('Lieferant wirklich löschen?');" />
    </asp:Panel>
    <asp:Label ID="lblMessage" runat="server" CssClass="message" EnableViewState="false" />
    <asp:Label ID="lblError" runat="server" CssClass="error" EnableViewState="false" />
    <asp:ValidationSummary ID="summary" runat="server" CssClass="errors" HeaderText="Bitte korrigieren Sie die Eingaben:" />
    <asp:Panel ID="pnlForm" runat="server" DefaultButton="btnSave" CssClass="form">
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="txtNumber" Text="Nummer" />
            <asp:TextBox ID="txtNumber" runat="server" ReadOnly="true" />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="txtName" Text="Name" />
            <asp:TextBox ID="txtName" runat="server" MaxLength="80" />
            <asp:RequiredFieldValidator runat="server" ControlToValidate="txtName" Display="Dynamic" CssClass="error" Text="*"
                ErrorMessage="Bitte geben Sie den Namen an." />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="txtCity" Text="Ort" />
            <asp:TextBox ID="txtCity" runat="server" MaxLength="60" />
            <asp:RequiredFieldValidator runat="server" ControlToValidate="txtCity" Display="Dynamic" CssClass="error" Text="*"
                ErrorMessage="Bitte geben Sie den Ort an." />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="txtEmail" Text="E-Mail" />
            <asp:TextBox ID="txtEmail" runat="server" MaxLength="120" />
            <asp:RegularExpressionValidator runat="server" ControlToValidate="txtEmail" Display="Dynamic" CssClass="error" Text="*"
                ValidationExpression="^[^@\s]+@[^@\s]+\.[^@\s]+$" ErrorMessage="Die E-Mail-Adresse ist ungültig." />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="txtPhone" Text="Telefon" />
            <asp:TextBox ID="txtPhone" runat="server" MaxLength="40" />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="ddlCategory" Text="Warengruppe" />
            <asp:DropDownList ID="ddlCategory" runat="server" AutoPostBack="true" OnSelectedIndexChanged="ddlCategory_SelectedIndexChanged" />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="ddlSubcategory" Text="Untergruppe" />
            <asp:DropDownList ID="ddlSubcategory" runat="server" />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="ddlPaymentTerms" Text="Zahlungsziel" />
            <asp:DropDownList ID="ddlPaymentTerms" runat="server" />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="ddlRating" Text="Einstufung" />
            <asp:DropDownList ID="ddlRating" runat="server" />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="txtLimit" Text="Bestelllimit" />
            <asp:TextBox ID="txtLimit" runat="server" MaxLength="12" />
            <asp:RequiredFieldValidator runat="server" ControlToValidate="txtLimit" Display="Dynamic" CssClass="error" Text="*"
                ErrorMessage="Bitte geben Sie das Bestelllimit an." />
            <asp:RangeValidator runat="server" ControlToValidate="txtLimit" Display="Dynamic" CssClass="error" Text="*"
                Type="Currency" MinimumValue="0" MaximumValue="100000"
                ErrorMessage="Das Bestelllimit muss ein Betrag zwischen 0 und 100.000 sein." />
        </div>
        <div class="row">
            <asp:Label runat="server" AssociatedControlID="txtIban" Text="IBAN" />
            <asp:TextBox ID="txtIban" runat="server" MaxLength="34" />
        </div>
        <div class="row">
            <asp:Button ID="btnSave" runat="server" Text="Speichern" OnClick="btnSave_Click" />
            <asp:Button ID="btnCancel" runat="server" Text="Abbrechen" OnClick="btnCancel_Click" CausesValidation="false" />
        </div>
    </asp:Panel>
</asp:Content>
