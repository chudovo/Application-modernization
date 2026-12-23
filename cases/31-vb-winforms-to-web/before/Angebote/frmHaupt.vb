Imports System.Data
Imports System.Windows.Forms

Public Class frmHaupt
    Inherits Form

    Friend WithEvents txtSuche As New TextBox()
    Friend WithEvents txtNr As New TextBox()
    Friend WithEvents lvAngebote As New ListView()
    Friend WithEvents lblAnzahl As New Label()
    Friend WithEvents btnNeu As New Button()
    Friend WithEvents btnOeffnen As New Button()
    Friend WithEvents btnAktualisieren As New Button()

    ' Alle Angebote. Wird beim Start und mit "Aktualisieren" geladen, die Suche filtert im Speicher.
    Private tabelle As DataTable

    Public Sub New()
        Text = "Angebote"
        ClientSize = New Drawing.Size(760, 480)
        Dim lblSuche As New Label() With {.Text = "Suche:", .Left = 12, .Top = 15, .Width = 50}
        txtSuche.Name = "txtSuche" : txtSuche.Left = 65 : txtSuche.Top = 12 : txtSuche.Width = 200
        Dim lblNr As New Label() With {.Text = "Nr.:", .Left = 290, .Top = 15, .Width = 30}
        txtNr.Name = "txtNr" : txtNr.Left = 322 : txtNr.Top = 12 : txtNr.Width = 60
        btnOeffnen.Name = "btnOeffnen" : btnOeffnen.Text = "Öffnen" : btnOeffnen.Left = 390 : btnOeffnen.Top = 10
        btnNeu.Name = "btnNeu" : btnNeu.Text = "Neu" : btnNeu.Left = 475 : btnNeu.Top = 10
        btnAktualisieren.Name = "btnAktualisieren" : btnAktualisieren.Text = "Aktualisieren" : btnAktualisieren.Left = 560 : btnAktualisieren.Top = 10 : btnAktualisieren.Width = 90
        lvAngebote.Name = "lvAngebote" : lvAngebote.Left = 12 : lvAngebote.Top = 45 : lvAngebote.Width = 736 : lvAngebote.Height = 400
        lvAngebote.View = View.Details : lvAngebote.FullRowSelect = True
        lvAngebote.Columns.Add("Nr.", 60) : lvAngebote.Columns.Add("Datum", 90) : lvAngebote.Columns.Add("Kunde", 240)
        lvAngebote.Columns.Add("Ort", 130) : lvAngebote.Columns.Add("Brutto", 100, HorizontalAlignment.Right) : lvAngebote.Columns.Add("Status", 100)
        lblAnzahl.Name = "lblAnzahl" : lblAnzahl.Left = 12 : lblAnzahl.Top = 452 : lblAnzahl.Width = 400
        Controls.AddRange(New Control() {lblSuche, txtSuche, lblNr, txtNr, btnOeffnen, btnNeu, btnAktualisieren, lvAngebote, lblAnzahl})
    End Sub

    Private Sub frmHaupt_Load(ByVal sender As Object, ByVal e As EventArgs) Handles MyBase.Load
        Text = "Angebote - " & Benutzer
        Laden()
    End Sub

    Private Sub Laden()
        tabelle = Lesen("SELECT a.Nr, a.Datum, k.Name, k.Ort, a.Brutto, a.Status FROM Angebot a, Kunde k " &
                        "WHERE k.KdNr = a.KdNr ORDER BY a.Nr DESC")
        Anzeigen()
    End Sub

    Private Sub Anzeigen()
        Dim suche As String = Trim(txtSuche.Text)
        Dim treffer As Integer = 0
        lvAngebote.BeginUpdate()
        lvAngebote.Items.Clear()
        For Each z As DataRow In tabelle.Rows
            If suche = "" OrElse InStr(z("Name"), suche) > 0 OrElse InStr(z("Ort"), suche) > 0 OrElse CStr(z("Nr")) = suche Then
                Dim eintrag As New ListViewItem(CStr(z("Nr")))
                eintrag.SubItems.Add(Format(CDate(z("Datum")), "Short Date"))
                eintrag.SubItems.Add(z("Name"))
                eintrag.SubItems.Add(z("Ort"))
                eintrag.SubItems.Add(Format(z("Brutto"), "#,##0.00"))
                eintrag.SubItems.Add(z("Status"))
                lvAngebote.Items.Add(eintrag)
                treffer = treffer + 1
            End If
        Next
        lvAngebote.EndUpdate()
        lblAnzahl.Text = treffer & " von " & tabelle.Rows.Count & " Angeboten"
    End Sub

    Private Sub txtSuche_TextChanged(ByVal sender As Object, ByVal e As EventArgs) Handles txtSuche.TextChanged
        If tabelle IsNot Nothing Then Anzeigen()
    End Sub

    Private Sub btnAktualisieren_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnAktualisieren.Click
        Laden()
    End Sub

    Private Sub btnNeu_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnNeu.Click
        AktAngebotNr = 0
        Dim f As New frmAngebot()
        f.Show()
    End Sub

    Private Sub btnOeffnen_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnOeffnen.Click
        If Not IsNumeric(txtNr.Text) Then
            Meldung("Bitte eine Angebotsnummer eingeben.")
            Exit Sub
        End If
        If Lesen("SELECT Nr FROM Angebot WHERE Nr = " & CInt(txtNr.Text)).Rows.Count = 0 Then
            Meldung("Angebot Nr. " & txtNr.Text & " gibt es nicht.")
            Exit Sub
        End If
        AktAngebotNr = CInt(txtNr.Text)
        Dim f As New frmAngebot()
        f.Show()
    End Sub

    Private Sub lvAngebote_DoubleClick(ByVal sender As Object, ByVal e As EventArgs) Handles lvAngebote.DoubleClick
        If lvAngebote.SelectedItems.Count = 0 Then Exit Sub
        txtNr.Text = lvAngebote.SelectedItems(0).Text
        btnOeffnen_Click(sender, e)
    End Sub

End Class
