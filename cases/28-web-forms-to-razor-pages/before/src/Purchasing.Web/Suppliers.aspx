<%@ Page Title="Lieferanten" Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="Suppliers.aspx.cs" Inherits="Purchasing.Web.SuppliersPage" %>
<asp:Content ContentPlaceHolderID="Main" runat="server">
    <h1>Lieferanten</h1>
    <div class="toolbar">
        <asp:Button ID="btnNew" runat="server" Text="Neuer Lieferant" OnClick="btnNew_Click" CausesValidation="false" />
        <asp:Button ID="btnExport" runat="server" Text="CSV-Export" OnClick="btnExport_Click" CausesValidation="false" />
    </div>
    <asp:Label ID="lblMessage" runat="server" CssClass="message" EnableViewState="false" />
    <asp:Panel ID="pnlFilter" runat="server" DefaultButton="btnSearch" CssClass="filter">
        <asp:Label runat="server" AssociatedControlID="txtSearch" Text="Suche" />
        <asp:TextBox ID="txtSearch" runat="server" />
        <asp:Label runat="server" AssociatedControlID="ddlCategory" Text="Warengruppe" />
        <asp:DropDownList ID="ddlCategory" runat="server" AutoPostBack="true" OnSelectedIndexChanged="ddlCategory_SelectedIndexChanged" />
        <asp:Button ID="btnSearch" runat="server" Text="Suchen" OnClick="btnSearch_Click" CausesValidation="false" />
        <asp:Button ID="btnReset" runat="server" Text="Zurücksetzen" OnClick="btnReset_Click" CausesValidation="false" />
    </asp:Panel>
    <p><asp:Label ID="lblCount" runat="server" /></p>
    <asp:GridView ID="grid" runat="server" AutoGenerateColumns="false" CssClass="grid" GridLines="None"
        AllowPaging="true" PageSize="10" AllowSorting="true" DataKeyNames="Id"
        OnPageIndexChanging="grid_PageIndexChanging" OnSorting="grid_Sorting" OnRowCommand="grid_RowCommand"
        EmptyDataText="Keine Lieferanten gefunden.">
        <Columns>
            <asp:BoundField DataField="Number" HeaderText="Nummer" SortExpression="Number" />
            <asp:HyperLinkField DataTextField="Name" HeaderText="Name" SortExpression="Name"
                DataNavigateUrlFields="Id" DataNavigateUrlFormatString="~/SupplierEdit.aspx?id={0}" />
            <asp:BoundField DataField="City" HeaderText="Ort" SortExpression="City" />
            <asp:BoundField DataField="Category" HeaderText="Warengruppe" />
            <asp:BoundField DataField="Rating" HeaderText="Einstufung" />
            <asp:BoundField DataField="CreditLimit" HeaderText="Bestelllimit" SortExpression="CreditLimit" DataFormatString="{0:C}" ItemStyle-CssClass="num" />
            <asp:BoundField DataField="Changed" HeaderText="Geändert" DataFormatString="{0:d}" />
            <asp:TemplateField HeaderText="Status">
                <ItemTemplate><%# (bool)Eval("Blocked") ? "gesperrt" : "aktiv" %></ItemTemplate>
            </asp:TemplateField>
            <asp:TemplateField>
                <ItemTemplate>
                    <asp:LinkButton runat="server" CommandName="Toggle" CommandArgument='<%# Eval("Id") %>'
                        Text='<%# (bool)Eval("Blocked") ? "Entsperren" : "Sperren" %>' CausesValidation="false" />
                </ItemTemplate>
            </asp:TemplateField>
        </Columns>
        <PagerSettings Mode="Numeric" />
        <PagerStyle CssClass="pager" />
    </asp:GridView>
</asp:Content>
