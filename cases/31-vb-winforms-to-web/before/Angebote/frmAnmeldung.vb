Imports System.Windows.Forms

Public Class frmAnmeldung
    Inherits Form

    Friend WithEvents txtBenutzer As New TextBox()
    Friend WithEvents btnOK As New Button()

    Public Sub New()
        Text = "Anmeldung"
        ClientSize = New Drawing.Size(260, 90)
        Dim lbl As New Label() With {.Text = "Benutzer:", .Left = 12, .Top = 15, .Width = 70}
        txtBenutzer.Name = "txtBenutzer" : txtBenutzer.Left = 90 : txtBenutzer.Top = 12 : txtBenutzer.Width = 150
        btnOK.Name = "btnOK" : btnOK.Text = "OK" : btnOK.Left = 165 : btnOK.Top = 50
        Controls.Add(lbl) : Controls.Add(txtBenutzer) : Controls.Add(btnOK)
        AcceptButton = btnOK
    End Sub

    Private Sub btnOK_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnOK.Click
        Dim t = Lesen("SELECT Name, Rolle FROM Benutzer")
        For Each z As DataRow In t.Rows
            If z("Name") = Trim(txtBenutzer.Text) Then
                Benutzer = z("Name")
                Rolle = z("Rolle")
                Close()
                Exit Sub
            End If
        Next
        Meldung("Benutzer " & txtBenutzer.Text & " ist nicht bekannt.")
    End Sub

End Class
