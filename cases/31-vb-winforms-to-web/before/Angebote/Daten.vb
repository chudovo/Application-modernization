Imports System.Data
Imports Microsoft.Data.Sqlite

' Datenzugriff. Die Datenbankdatei liegt auf dem Server-Laufwerk, jeder Arbeitsplatz öffnet sie selbst.
Module Daten

    Public Function Verbindung() As SqliteConnection
        Dim pfad As String = Environment.GetEnvironmentVariable("ANGEBOTE_DB")
        If pfad = "" Then pfad = "angebote.db"
        Dim con As New SqliteConnection("Data Source=" & pfad & ";Pooling=False;Default Timeout=10")
        con.Open()
        Return con
    End Function

    Public Function Lesen(ByVal sql As String) As DataTable
        Dim tabelle As New DataTable()
        Using con = Verbindung()
            Dim cmd = con.CreateCommand()
            cmd.CommandText = sql
            Using leser = cmd.ExecuteReader()
                For i = 0 To leser.FieldCount - 1
                    tabelle.Columns.Add(leser.GetName(i), GetType(Object))
                Next
                While leser.Read()
                    Dim zeile = tabelle.NewRow()
                    For i = 0 To leser.FieldCount - 1
                        zeile(i) = leser.GetValue(i)
                    Next
                    tabelle.Rows.Add(zeile)
                End While
            End Using
        End Using
        Return tabelle
    End Function

    Public Function Ausfuehren(ByVal sql As String) As Long
        Using con = Verbindung()
            Dim cmd = con.CreateCommand()
            cmd.CommandText = sql
            cmd.ExecuteNonQuery()
            cmd.CommandText = "SELECT last_insert_rowid()"
            Return CLng(cmd.ExecuteScalar())
        End Using
    End Function

    ' Text für SQL: Hochkomma verdoppeln.
    Public Function SqlText(ByVal wert As String) As String
        Return "'" & Replace(wert & "", "'", "''") & "'"
    End Function

    ' Zahl für SQL: der Rechner schreibt ein Komma, die Datenbank will einen Punkt.
    Public Function SqlZahl(ByVal wert As Double) As String
        Return Replace(CStr(wert), ",", ".")
    End Function

End Module
