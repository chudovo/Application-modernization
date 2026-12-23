using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Angebote.Web;

public record Kunde(int KdNr, string Name, string Ort, string Sperrvermerk, double Kreditlimit, double OffenePosten);

public record Artikel(string ArtNr, string Bezeichnung, double PreisPro100, int VE);

public record Position(long Id, string ArtNr, string Bezeichnung, int Menge, double Einzelpreis, double Betrag, double Zuschlag);

public record Kopf(int Nr, int KdNr, string GueltigBis, double RabattProzent, string Status, string GeaendertVon, string GeaendertAm,
                   string FreigegebenVon, string GesperrtVon, string GesperrtAm);

public record Listenzeile(int Nr, string Datum, string Kunde, string Ort, double Brutto, string Status);

/// <summary>
/// One unit of work on the database: a connection and, for writing, a transaction.
/// The database is the one the desktop application uses, table for table; nothing was added to it.
/// </summary>
public sealed class Db : IDisposable
{
    readonly SqliteConnection con;
    SqliteTransaction tx;

    public Db(bool schreiben = false)
    {
        var pfad = Environment.GetEnvironmentVariable("ANGEBOTE_DB");
        if (string.IsNullOrEmpty(pfad)) pfad = "angebote.db";
        con = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = pfad, Pooling = false, DefaultTimeout = 10 }.ToString());
        con.Open();
        con.CreateFunction("enthaelt", (string text, string suche) => Deutsch.Enthaelt(text, suche));
        // Takes the write lock at once: what is read in here is still true when it is written.
        if (schreiben) tx = con.BeginTransaction(deferred: false);
    }

    public void Commit() => tx.Commit();

    public void Dispose()
    {
        tx?.Dispose();
        con.Dispose();
    }

    SqliteCommand Cmd(string sql, params object[] args)
    {
        var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (i + 1), args[i] ?? DBNull.Value);
        return cmd;
    }

    List<T> Lesen<T>(Func<SqliteDataReader, T> zeile, string sql, params object[] args)
    {
        using var cmd = Cmd(sql, args);
        using var leser = cmd.ExecuteReader();
        var liste = new List<T>();
        while (leser.Read()) liste.Add(zeile(leser));
        return liste;
    }

    static string Text(SqliteDataReader r, int i) => r.IsDBNull(i) ? "" : r.GetString(i);

    public (string Name, string Rolle)? Benutzer(string name)
    {
        var alle = Lesen(r => (r.GetString(0), r.GetString(1)), "SELECT Name, Rolle FROM Benutzer");
        foreach (var b in alle)
            if (Deutsch.Gleich(b.Item1, (name ?? "").Trim())) return b;
        return null;
    }

    public List<Kunde> Kunden() =>
        Lesen(r => new Kunde(r.GetInt32(0), r.GetString(1), r.GetString(2), Text(r, 3), r.GetDouble(4), r.GetDouble(5)),
            "SELECT KdNr, Name, Ort, Sperrvermerk, Kreditlimit, OffenePosten FROM Kunde ORDER BY Name");

    public List<Artikel> Artikel() =>
        Lesen(r => new Artikel(r.GetString(0), r.GetString(1), r.GetDouble(2), r.GetInt32(3)), "SELECT ArtNr, Bezeichnung, PreisPro100, VE FROM Artikel");

    public Kopf Kopf(int nr) =>
        Lesen(r => new Kopf(r.GetInt32(0), r.GetInt32(1), r.GetString(2), r.GetDouble(3), r.GetString(4), Text(r, 5), Text(r, 6), Text(r, 7), Text(r, 8), Text(r, 9)),
            "SELECT Nr, KdNr, GueltigBis, RabattProzent, Status, GeaendertVon, GeaendertAm, FreigegebenVon, GesperrtVon, GesperrtAm FROM Angebot WHERE Nr = $1", nr)
        .FirstOrDefault();

    public List<Position> Positionen(int nr) =>
        Lesen(r => new Position(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetDouble(4), r.GetDouble(5), r.GetDouble(6)),
            "SELECT p.Id, p.ArtNr, r.Bezeichnung, p.Menge, p.Einzelpreis, p.Betrag, p.Zuschlag FROM Position p JOIN Artikel r ON r.ArtNr = p.ArtNr " +
            "WHERE p.AngebotNr = $1 ORDER BY p.Pos", nr);

    public const int Seitenlaenge = 50;

    /// <summary>One page of the list. The desktop application loaded every quote and filtered in memory.</summary>
    public (List<Listenzeile> Zeilen, int Treffer, int Alle) Liste(string suche, int seite)
    {
        suche = (suche ?? "").Trim();
        const string wo = "FROM Angebot a JOIN Kunde k ON k.KdNr = a.KdNr WHERE ($1 = '' OR enthaelt(k.Name, $1) OR enthaelt(k.Ort, $1) OR CAST(a.Nr AS TEXT) = $1)";
        var zeilen = Lesen(r => new Listenzeile(r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetDouble(4), r.GetString(5)),
            "SELECT a.Nr, a.Datum, k.Name, k.Ort, a.Brutto, a.Status " + wo + " ORDER BY a.Nr DESC LIMIT $2 OFFSET $3", suche, Seitenlaenge, (seite - 1) * Seitenlaenge);
        using var treffer = Cmd("SELECT COUNT(*) " + wo, suche);
        using var alle = Cmd("SELECT COUNT(*) FROM Angebot");
        return (zeilen, Convert.ToInt32(treffer.ExecuteScalar()), Convert.ToInt32(alle.ExecuteScalar()));
    }

    /// <summary>
    /// What a quote looked like when a page showed it. A page sends this back with its changes; if the quote
    /// looks different by then, somebody else has saved, in the browser or on a workplace.
    /// </summary>
    public static string Stand(Kopf kopf, List<Position> positionen)
    {
        var text = new StringBuilder();
        text.Append(CultureInfo.InvariantCulture, $"{kopf.Nr}|{kopf.KdNr}|{kopf.GueltigBis}|{kopf.RabattProzent:R}|{kopf.Status}|{kopf.GeaendertVon}|{kopf.GeaendertAm}");
        foreach (var p in positionen) text.Append(CultureInfo.InvariantCulture, $"|{p.Id}:{p.ArtNr}:{p.Menge}:{p.Betrag:R}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())));
    }

    /// <summary>
    /// The desktop application writes numbers into its SQL as text, and Visual Basic gives a Double 15 significant
    /// digits there: 95.08999999999999 is stored as 95.09. Both applications must store the same number.
    /// </summary>
    static double WieVb(double wert) => double.Parse(wert.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    public int Speichern(int? nr, Kunde kunde, DateTime gueltigBis, double prozent, double netto, double mwst, double brutto, int stueck,
                         IEnumerable<Position> positionen, string benutzer, string limitBestaetigtVon)
    {
        var jetzt = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
        var bis = gueltigBis.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        if (nr == null)
        {
            using var neu = Cmd("""
                INSERT INTO Angebot (KdNr, Datum, GueltigBis, RabattProzent, Netto, MwSt, Brutto, Stueck, Status, AngelegtVon, GeaendertVon, GeaendertAm,
                                     FreigegebenVon, LimitBestaetigtVon, GesperrtVon, GesperrtAm)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, 'offen', $9, $9, $10, '', $11, '', '');
                SELECT last_insert_rowid();
                """, kunde.KdNr, DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), bis, prozent, WieVb(netto), WieVb(mwst), WieVb(brutto), stueck,
                benutzer, jetzt, limitBestaetigtVon);
            nr = Convert.ToInt32(neu.ExecuteScalar());
        }
        else
        {
            using var alt = Cmd("""
                UPDATE Angebot SET KdNr = $2, GueltigBis = $3, RabattProzent = $4, Netto = $5, MwSt = $6, Brutto = $7, Stueck = $8,
                                   GeaendertVon = $9, GeaendertAm = $10, LimitBestaetigtVon = $11 WHERE Nr = $1;
                DELETE FROM Position WHERE AngebotNr = $1;
                """, nr, kunde.KdNr, bis, prozent, WieVb(netto), WieVb(mwst), WieVb(brutto), stueck, benutzer, jetzt, limitBestaetigtVon);
            alt.ExecuteNonQuery();
        }
        var pos = 0;
        foreach (var p in positionen)
        {
            using var zeile = Cmd("INSERT INTO Position (AngebotNr, Pos, ArtNr, Menge, Einzelpreis, Betrag, Zuschlag) VALUES ($1, $2, $3, $4, $5, $6, $7)",
                nr, ++pos, p.ArtNr, p.Menge, WieVb(p.Einzelpreis), WieVb(p.Betrag), WieVb(p.Zuschlag));
            zeile.ExecuteNonQuery();
        }
        return nr.Value;
    }

    public void Freigeben(int nr, string benutzer)
    {
        using var cmd = Cmd("UPDATE Angebot SET Status = 'freigegeben', FreigegebenVon = $2 WHERE Nr = $1", nr, benutzer);
        cmd.ExecuteNonQuery();
    }
}
