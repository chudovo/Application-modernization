' Rechenregeln. Aus modRechnen.bas der VB6-Fassung, seit 2009 unverändert.
Module Rechnen

    ' Kaufmännisch auf Cent.
    Public Function Runden(ByVal wert As Double) As Double
        Runden = CLng(wert * 100) / 100
    End Function

    ' Preise gelten je 100 Stück.
    Public Function Positionsbetrag(ByVal menge As Integer, ByVal preisPro100 As Double) As Double
        Positionsbetrag = Runden(menge * preisPro100 / 100)
    End Function

    ' Mindermengenzuschlag: weniger als eine halbe Verpackungseinheit.
    Public Function Zuschlag(ByVal menge As Integer, ByVal ve As Integer) As Double
        If menge / ve < 0.5 Then
            Zuschlag = ZuschlagBetrag
        Else
            Zuschlag = 0
        End If
    End Function

    Public Function Rabattbetrag(ByVal summe As Double, ByVal prozent As Double) As Double
        Rabattbetrag = Runden(summe * prozent / 100)
    End Function

    Public Function MwSt(ByVal netto As Double) As Double
        MwSt = Runden(netto * MwStSatz / 100)
    End Function

End Module
