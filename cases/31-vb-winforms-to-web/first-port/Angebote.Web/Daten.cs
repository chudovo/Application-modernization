using System.Data;
using Microsoft.Data.Sqlite;

namespace Angebote.ErsterPort;

// Daten.vb, translated.
public static class Daten
{
    public static SqliteConnection Verbindung()
    {
        var pfad = Environment.GetEnvironmentVariable("ANGEBOTE_DB");
        if (string.IsNullOrEmpty(pfad)) pfad = "angebote.db";
        var con = new SqliteConnection("Data Source=" + pfad + ";Pooling=False;Default Timeout=10");
        con.Open();
        return con;
    }

    public static DataTable Lesen(string sql)
    {
        var tabelle = new DataTable();
        using (var con = Verbindung())
        {
            var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            using (var leser = cmd.ExecuteReader())
            {
                for (var i = 0; i < leser.FieldCount; i++)
                    tabelle.Columns.Add(leser.GetName(i), typeof(object));
                while (leser.Read())
                {
                    var zeile = tabelle.NewRow();
                    for (var i = 0; i < leser.FieldCount; i++)
                        zeile[i] = leser.GetValue(i);
                    tabelle.Rows.Add(zeile);
                }
            }
        }
        return tabelle;
    }

    public static long Ausfuehren(string sql)
    {
        using (var con = Verbindung())
        {
            var cmd = con.CreateCommand();
            cmd.CommandText = sql;
            cmd.ExecuteNonQuery();
            cmd.CommandText = "SELECT last_insert_rowid()";
            return (long)cmd.ExecuteScalar();
        }
    }

    public static string SqlText(string wert)
    {
        return "'" + (wert + "").Replace("'", "''") + "'";
    }

    public static string SqlZahl(double wert)
    {
        return wert.ToString().Replace(",", ".");
    }
}
