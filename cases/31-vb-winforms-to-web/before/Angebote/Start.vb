Imports System.Windows.Forms

Module Start

    <STAThread()>
    Sub Main()
        Application.EnableVisualStyles()
        Dim anmeldung As New frmAnmeldung()
        anmeldung.ShowDialog()
        If Benutzer = "" Then Exit Sub
        Application.Run(New frmHaupt())
    End Sub

End Module
