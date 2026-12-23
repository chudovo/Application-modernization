Imports System.Data
Imports System.Windows.Forms

Public Class frmAngebot
    Inherits Form

    Friend WithEvents cboKunde As New ComboBox()
    Friend WithEvents txtArtNr As New TextBox()
    Friend WithEvents txtMenge As New TextBox()
    Friend WithEvents btnHinzufuegen As New Button()
    Friend WithEvents lvPositionen As New ListView()
    Friend WithEvents txtRabatt As New TextBox()
    Friend WithEvents txtGueltigBis As New TextBox()
    Friend WithEvents lblNetto As New Label()
    Friend WithEvents lblMwSt As New Label()
    Friend WithEvents lblBrutto As New Label()
    Friend WithEvents lblStatus As New Label()
    Friend WithEvents lblHinweis As New Label()
    Friend WithEvents btnSpeichern As New Button()
    Friend WithEvents btnFreigeben As New Button()
    Friend WithEvents btnSchliessen As New Button()

    Private nr As Integer
    Private status As String = "offen"
    Private kunden As DataTable
    Private artikel As DataTable
    Private positionen As New DataTable()
    Private gesperrtVonMir As Boolean = False

    Private netto As Double
    Private steuer As Double
    Private brutto As Double

    Public Sub New()
        ClientSize = New Drawing.Size(640, 470)
        Dim l1 As New Label() With {.Text = "Kunde:", .Left = 12, .Top = 15, .Width = 70}
        cboKunde.Name = "cboKunde" : cboKunde.Left = 90 : cboKunde.Top = 12 : cboKunde.Width = 300
        cboKunde.DropDownStyle = ComboBoxStyle.DropDownList
        Dim l2 As New Label() With {.Text = "Artikel:", .Left = 12, .Top = 48, .Width = 70}
        txtArtNr.Name = "txtArtNr" : txtArtNr.Left = 90 : txtArtNr.Top = 45 : txtArtNr.Width = 140
        Dim l3 As New Label() With {.Text = "Menge:", .Left = 245, .Top = 48, .Width = 50}
        txtMenge.Name = "txtMenge" : txtMenge.Left = 300 : txtMenge.Top = 45 : txtMenge.Width = 70
        btnHinzufuegen.Name = "btnHinzufuegen" : btnHinzufuegen.Text = "Hinzufügen" : btnHinzufuegen.Left = 385 : btnHinzufuegen.Top = 43 : btnHinzufuegen.Width = 90
        lvPositionen.Name = "lvPositionen" : lvPositionen.Left = 12 : lvPositionen.Top = 78 : lvPositionen.Width = 616 : lvPositionen.Height = 220
        lvPositionen.View = View.Details : lvPositionen.FullRowSelect = True
        lvPositionen.Columns.Add("Artikel", 110) : lvPositionen.Columns.Add("Bezeichnung", 200)
        lvPositionen.Columns.Add("Menge", 70, HorizontalAlignment.Right) : lvPositionen.Columns.Add("Preis/100", 70, HorizontalAlignment.Right)
        lvPositionen.Columns.Add("Betrag", 80, HorizontalAlignment.Right) : lvPositionen.Columns.Add("Zuschlag", 70, HorizontalAlignment.Right)
        Dim l4 As New Label() With {.Text = "Rabatt %:", .Left = 12, .Top = 313, .Width = 70}
        txtRabatt.Name = "txtRabatt" : txtRabatt.Left = 90 : txtRabatt.Top = 310 : txtRabatt.Width = 60
        Dim l5 As New Label() With {.Text = "Gültig bis:", .Left = 170, .Top = 313, .Width = 70}
        txtGueltigBis.Name = "txtGueltigBis" : txtGueltigBis.Left = 245 : txtGueltigBis.Top = 310 : txtGueltigBis.Width = 90
        Dim l6 As New Label() With {.Text = "Netto:", .Left = 430, .Top = 313, .Width = 60}
        lblNetto.Name = "lblNetto" : lblNetto.Left = 500 : lblNetto.Top = 313 : lblNetto.Width = 120 : lblNetto.TextAlign = Drawing.ContentAlignment.TopRight
        Dim l7 As New Label() With {.Text = "MwSt 19 %:", .Left = 430, .Top = 338, .Width = 70}
        lblMwSt.Name = "lblMwSt" : lblMwSt.Left = 500 : lblMwSt.Top = 338 : lblMwSt.Width = 120 : lblMwSt.TextAlign = Drawing.ContentAlignment.TopRight
        Dim l8 As New Label() With {.Text = "Brutto:", .Left = 430, .Top = 363, .Width = 60}
        lblBrutto.Name = "lblBrutto" : lblBrutto.Left = 500 : lblBrutto.Top = 363 : lblBrutto.Width = 120 : lblBrutto.TextAlign = Drawing.ContentAlignment.TopRight
        Dim l9 As New Label() With {.Text = "Status:", .Left = 12, .Top = 345, .Width = 70}
        lblStatus.Name = "lblStatus" : lblStatus.Left = 90 : lblStatus.Top = 345 : lblStatus.Width = 200
        lblHinweis.Name = "lblHinweis" : lblHinweis.Left = 12 : lblHinweis.Top = 395 : lblHinweis.Width = 616 : lblHinweis.ForeColor = Drawing.Color.Firebrick
        btnSpeichern.Name = "btnSpeichern" : btnSpeichern.Text = "Speichern" : btnSpeichern.Left = 372 : btnSpeichern.Top = 430
        btnFreigeben.Name = "btnFreigeben" : btnFreigeben.Text = "Freigeben" : btnFreigeben.Left = 458 : btnFreigeben.Top = 430
        btnSchliessen.Name = "btnSchliessen" : btnSchliessen.Text = "Schließen" : btnSchliessen.Left = 544 : btnSchliessen.Top = 430
        Controls.AddRange(New Control() {l1, cboKunde, l2, txtArtNr, l3, txtMenge, btnHinzufuegen, lvPositionen, l4, txtRabatt, l5, txtGueltigBis,
                                         l6, lblNetto, l7, lblMwSt, l8, lblBrutto, l9, lblStatus, lblHinweis, btnSpeichern, btnFreigeben, btnSchliessen})
        positionen.Columns.Add("ArtNr") : positionen.Columns.Add("Bezeichnung")
        positionen.Columns.Add("Menge", GetType(Object)) : positionen.Columns.Add("Einzelpreis", GetType(Object))
        positionen.Columns.Add("Betrag", GetType(Object)) : positionen.Columns.Add("Zuschlag", GetType(Object))
    End Sub

    Private Sub frmAngebot_Load(ByVal sender As Object, ByVal e As EventArgs) Handles MyBase.Load
        nr = AktAngebotNr
        kunden = Lesen("SELECT * FROM Kunde ORDER BY Name")
        For Each k As DataRow In kunden.Rows
            cboKunde.Items.Add(k("Name"))
        Next
        artikel = Lesen("SELECT * FROM Artikel")

        If nr = 0 Then
            Text = "Neues Angebot"
            txtRabatt.Text = "0"
            txtGueltigBis.Text = Format(Today.AddDays(30), "Short Date")
            lblStatus.Text = "neu"
        Else
            Dim a As DataRow = Lesen("SELECT * FROM Angebot WHERE Nr = " & nr).Rows(0)
            Text = "Angebot " & nr
            For i = 0 To kunden.Rows.Count - 1
                If kunden.Rows(i)("KdNr") = a("KdNr") Then cboKunde.SelectedIndex = i
            Next
            txtRabatt.Text = CStr(a("RabattProzent"))
            txtGueltigBis.Text = Format(CDate(a("GueltigBis")), "Short Date")
            status = a("Status")
            lblStatus.Text = status

            Dim p = Lesen("SELECT p.ArtNr, r.Bezeichnung, p.Menge, p.Einzelpreis, p.Betrag, p.Zuschlag FROM Position p, Artikel r " &
                          "WHERE r.ArtNr = p.ArtNr AND p.AngebotNr = " & nr & " ORDER BY p.Pos")
            For Each z As DataRow In p.Rows
                positionen.Rows.Add(z("ArtNr"), z("Bezeichnung"), z("Menge"), z("Einzelpreis"), z("Betrag"), z("Zuschlag"))
            Next

            ' Satzsperre: wer das Angebot offen hat, steht in der Tabelle.
            Dim sperre As String = a("GesperrtVon") & ""
            If sperre <> "" And sperre <> Benutzer Then
                lblHinweis.Text = "Wird gerade von " & sperre & " bearbeitet (seit " & a("GesperrtAm") & "). Nur Ansicht."
                btnSpeichern.Enabled = False
                btnHinzufuegen.Enabled = False
            Else
                Ausfuehren("UPDATE Angebot SET GesperrtVon = " & SqlText(Benutzer) & ", GesperrtAm = " & SqlText(Format(Now, "dd.MM.yyyy HH:mm")) & " WHERE Nr = " & nr)
                gesperrtVonMir = True
            End If

            If status = "freigegeben" And Not IstLeitung() Then
                lblHinweis.Text = "Freigegeben von " & a("FreigegebenVon") & ". Änderungen nur durch die Leitung."
                btnSpeichern.Enabled = False
                btnHinzufuegen.Enabled = False
            End If
        End If

        btnFreigeben.Enabled = IstLeitung() And nr <> 0 And status = "offen" And gesperrtVonMir
        PositionenAnzeigen()
        Berechnen()
    End Sub

    Private Sub PositionenAnzeigen()
        lvPositionen.Items.Clear()
        For Each p As DataRow In positionen.Rows
            Dim eintrag As New ListViewItem(CStr(p("ArtNr")))
            eintrag.SubItems.Add(p("Bezeichnung"))
            eintrag.SubItems.Add(CStr(p("Menge")))
            eintrag.SubItems.Add(Format(p("Einzelpreis"), "#,##0.00"))
            eintrag.SubItems.Add(Format(p("Betrag"), "#,##0.00"))
            eintrag.SubItems.Add(Format(p("Zuschlag"), "#,##0.00"))
            lvPositionen.Items.Add(eintrag)
        Next
    End Sub

    Private Sub Berechnen()
        Dim summe As Double = 0
        For Each p As DataRow In positionen.Rows
            summe = summe + p("Betrag") + p("Zuschlag")
        Next
        Dim prozent As Double = 0
        If IsNumeric(txtRabatt.Text) Then prozent = CDbl(txtRabatt.Text)
        netto = summe - Rabattbetrag(summe, prozent)
        steuer = MwSt(netto)
        brutto = netto + steuer
        lblNetto.Text = Format(netto, "#,##0.00")
        lblMwSt.Text = Format(steuer, "#,##0.00")
        lblBrutto.Text = Format(brutto, "#,##0.00")
    End Sub

    Private Sub txtRabatt_TextChanged(ByVal sender As Object, ByVal e As EventArgs) Handles txtRabatt.TextChanged
        Berechnen()
    End Sub

    Private Sub btnHinzufuegen_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnHinzufuegen.Click
        If Not IsNumeric(txtMenge.Text) Then
            Meldung("Bitte eine Menge eingeben.")
            Exit Sub
        End If
        Dim menge As Integer = CInt(txtMenge.Text)
        If menge <= 0 Then
            Meldung("Die Menge muss größer als 0 sein.")
            Exit Sub
        End If
        Dim gefunden As DataRow = Nothing
        For Each art As DataRow In artikel.Rows
            If art("ArtNr") = Trim(txtArtNr.Text) Then
                gefunden = art
                Exit For
            End If
        Next
        If gefunden Is Nothing Then
            Meldung("Artikel " & txtArtNr.Text & " nicht gefunden.")
            Exit Sub
        End If
        Dim preis As Double = gefunden("PreisPro100")
        Dim ve As Integer = gefunden("VE")
        positionen.Rows.Add(gefunden("ArtNr"), gefunden("Bezeichnung"), menge, preis, Positionsbetrag(menge, preis), Zuschlag(menge, ve))
        txtArtNr.Text = ""
        txtMenge.Text = ""
        PositionenAnzeigen()
        Berechnen()
    End Sub

    Private Sub btnSpeichern_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnSpeichern.Click
        Try
            If cboKunde.SelectedIndex < 0 Then
                Meldung("Bitte einen Kunden wählen.")
                Exit Sub
            End If
            If positionen.Rows.Count = 0 Then
                Meldung("Das Angebot hat keine Positionen.")
                Exit Sub
            End If
            Dim kunde As DataRow = kunden.Rows(cboKunde.SelectedIndex)
            Dim vermerk As String
            If Not IsDBNull(kunde("Sperrvermerk")) Then vermerk = kunde("Sperrvermerk")
            If vermerk <> "" Then
                Meldung("Kunde gesperrt: " & vermerk)
                Exit Sub
            End If
            If Not IsNumeric(txtRabatt.Text) Then
                Meldung("Rabatt ist keine Zahl.")
                Exit Sub
            End If
            Dim prozent As Double = CDbl(txtRabatt.Text)
            If prozent < 0 Or prozent > 25 Then
                Meldung("Rabatt nur von 0 bis 25 %.")
                Exit Sub
            End If
            If Not IsDate(txtGueltigBis.Text) Then
                Meldung("Gültig bis ist kein Datum.")
                Exit Sub
            End If
            Dim gueltigBis As Date = CDate(txtGueltigBis.Text)

            Dim stueck As Short = 0
            For Each p As DataRow In positionen.Rows
                stueck = stueck + p("Menge")
            Next

            Berechnen()

            Dim bestaetigt As String = ""
            If kunde("OffenePosten") + brutto > kunde("Kreditlimit") Then
                If Not Frage("Der Kunde hat offene Posten von " & Format(kunde("OffenePosten"), "#,##0.00") & " EUR bei einem Kreditlimit von " &
                             Format(kunde("Kreditlimit"), "#,##0.00") & " EUR. Trotzdem speichern?") Then
                    Exit Sub
                End If
                bestaetigt = Benutzer
            End If

            Dim jetzt As String = Format(Now, "yyyy-MM-dd HH:mm:ss")
            If nr = 0 Then
                nr = Ausfuehren("INSERT INTO Angebot (KdNr, Datum, GueltigBis, RabattProzent, Netto, MwSt, Brutto, Stueck, Status, " &
                                "AngelegtVon, GeaendertVon, GeaendertAm, FreigegebenVon, LimitBestaetigtVon, GesperrtVon, GesperrtAm) VALUES (" &
                                kunde("KdNr") & ", " & SqlText(Format(Today, "yyyy-MM-dd")) & ", " & SqlText(Format(gueltigBis, "yyyy-MM-dd")) & ", " &
                                SqlZahl(prozent) & ", " & SqlZahl(netto) & ", " & SqlZahl(steuer) & ", " & SqlZahl(brutto) & ", " & stueck & ", 'offen', " &
                                SqlText(Benutzer) & ", " & SqlText(Benutzer) & ", " & SqlText(jetzt) & ", '', " & SqlText(bestaetigt) & ", " &
                                SqlText(Benutzer) & ", " & SqlText(Format(Now, "dd.MM.yyyy HH:mm")) & ")")
                gesperrtVonMir = True
                status = "offen"
                lblStatus.Text = status
            Else
                Ausfuehren("UPDATE Angebot SET KdNr = " & kunde("KdNr") & ", GueltigBis = " & SqlText(Format(gueltigBis, "yyyy-MM-dd")) &
                           ", RabattProzent = " & SqlZahl(prozent) & ", Netto = " & SqlZahl(netto) & ", MwSt = " & SqlZahl(steuer) &
                           ", Brutto = " & SqlZahl(brutto) & ", Stueck = " & stueck & ", GeaendertVon = " & SqlText(Benutzer) &
                           ", GeaendertAm = " & SqlText(jetzt) & ", LimitBestaetigtVon = " & SqlText(bestaetigt) & " WHERE Nr = " & nr)
                Ausfuehren("DELETE FROM Position WHERE AngebotNr = " & nr)
            End If
            Dim pos As Integer = 0
            For Each p As DataRow In positionen.Rows
                pos = pos + 1
                Ausfuehren("INSERT INTO Position (AngebotNr, Pos, ArtNr, Menge, Einzelpreis, Betrag, Zuschlag) VALUES (" & nr & ", " & pos & ", " &
                           SqlText(p("ArtNr")) & ", " & p("Menge") & ", " & SqlZahl(p("Einzelpreis")) & ", " & SqlZahl(p("Betrag")) & ", " & SqlZahl(p("Zuschlag")) & ")")
            Next
            Text = "Angebot " & nr
            btnFreigeben.Enabled = IstLeitung() And status = "offen"
            Meldung("Angebot Nr. " & nr & " gespeichert.")
        Catch ex As Exception
            Meldung("Fehler beim Speichern: " & ex.Message)
        End Try
    End Sub

    Private Sub btnFreigeben_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnFreigeben.Click
        Ausfuehren("UPDATE Angebot SET Status = 'freigegeben', FreigegebenVon = " & SqlText(Benutzer) & " WHERE Nr = " & nr)
        status = "freigegeben"
        lblStatus.Text = status
        btnFreigeben.Enabled = False
        Meldung("Angebot Nr. " & nr & " freigegeben.")
    End Sub

    Private Sub btnSchliessen_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnSchliessen.Click
        Close()
    End Sub

    Private Sub frmAngebot_FormClosed(ByVal sender As Object, ByVal e As FormClosedEventArgs) Handles MyBase.FormClosed
        If gesperrtVonMir And nr <> 0 Then
            Ausfuehren("UPDATE Angebot SET GesperrtVon = '', GesperrtAm = '' WHERE Nr = " & nr & " AND GesperrtVon = " & SqlText(Benutzer))
        End If
    End Sub

End Class
