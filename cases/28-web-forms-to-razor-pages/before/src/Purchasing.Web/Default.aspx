<%@ Page Title="Lieferantenverwaltung" Language="C#" MasterPageFile="~/Site.Master" AutoEventWireup="true" CodeBehind="Default.aspx.cs" Inherits="Purchasing.Web.DefaultPage" %>
<asp:Content ContentPlaceHolderID="Main" runat="server">
    <h1>Start</h1>
    <p><asp:Label ID="lblSummary" runat="server" /></p>
    <p><asp:HyperLink runat="server" NavigateUrl="~/Suppliers.aspx" Text="Zur Lieferantenliste" /></p>
</asp:Content>
