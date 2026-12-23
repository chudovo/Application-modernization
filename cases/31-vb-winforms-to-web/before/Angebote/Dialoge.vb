' Meldungen und Rückfragen.
'
' Die einzige Änderung an der Anwendung für diesen Fall: MsgBox wurde bisher an jeder Stelle direkt
' aufgerufen. Jetzt geht jeder Aufruf durch dieses Modul, damit ein Testlauf die Frage beantworten kann,
' ohne dass ein Fenster auf eine Maus wartet.
Public Interface IDialogVertreter
    Sub Meldung(ByVal text As String)
    Function Frage(ByVal text As String) As Boolean
End Interface

Public Module Dialoge

    Public Vertreter As IDialogVertreter = Nothing

    Public Sub Meldung(ByVal text As String)
        If Vertreter IsNot Nothing Then
            Vertreter.Meldung(text)
        Else
            MeldungAmBildschirm(text)
        End If
    End Sub

    Public Function Frage(ByVal text As String) As Boolean
        If Vertreter IsNot Nothing Then
            Return Vertreter.Frage(text)
        End If
        Return FrageAmBildschirm(text)
    End Function

    Private Sub MeldungAmBildschirm(ByVal text As String)
        MsgBox(text, MsgBoxStyle.Information, "Angebote")
    End Sub

    Private Function FrageAmBildschirm(ByVal text As String) As Boolean
        Return MsgBox(text, MsgBoxStyle.YesNo Or MsgBoxStyle.Question, "Angebote") = MsgBoxResult.Yes
    End Function

End Module
