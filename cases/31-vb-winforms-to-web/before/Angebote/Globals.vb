' Globale Variablen. Aus modGlobal.bas der VB6-Fassung.
Module Globals

    Public Benutzer As String = ""
    Public Rolle As String = ""

    ' Wird von frmHaupt gesetzt, bevor frmAngebot geöffnet wird. 0 = neues Angebot.
    Public AktAngebotNr As Integer = 0

    Public Const MwStSatz As Double = 19
    Public Const ZuschlagBetrag As Double = 3.5

    Public Function IstLeitung() As Boolean
        Return Rolle = "LEITUNG"
    End Function

End Module
