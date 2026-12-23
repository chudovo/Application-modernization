using System.Globalization;
using Microsoft.Data.Sqlite;

// The database all three versions work on, and the data every check starts from.
public static class Seed
{
    public static string Path => Environment.GetEnvironmentVariable("ANGEBOTE_DB") ?? "angebote.db";

    public static SqliteConnection Open()
    {
        var con = new SqliteConnection($"Data Source={Path};Pooling=False");
        con.Open();
        return con;
    }

    const string Schema = """
        CREATE TABLE IF NOT EXISTS Benutzer (Name TEXT PRIMARY KEY, Rolle TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS Kunde (KdNr INTEGER PRIMARY KEY, Name TEXT NOT NULL, Ort TEXT NOT NULL, Sperrvermerk TEXT,
                                          Kreditlimit REAL NOT NULL, OffenePosten REAL NOT NULL);
        CREATE TABLE IF NOT EXISTS Artikel (ArtNr TEXT PRIMARY KEY, Bezeichnung TEXT NOT NULL, PreisPro100 REAL NOT NULL, VE INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS Angebot (Nr INTEGER PRIMARY KEY AUTOINCREMENT, KdNr INTEGER NOT NULL, Datum TEXT NOT NULL, GueltigBis TEXT NOT NULL,
                                            RabattProzent REAL NOT NULL, Netto REAL NOT NULL, MwSt REAL NOT NULL, Brutto REAL NOT NULL, Stueck INTEGER NOT NULL,
                                            Status TEXT NOT NULL, AngelegtVon TEXT, GeaendertVon TEXT, GeaendertAm TEXT, FreigegebenVon TEXT,
                                            LimitBestaetigtVon TEXT, GesperrtVon TEXT, GesperrtAm TEXT);
        CREATE TABLE IF NOT EXISTS Position (Id INTEGER PRIMARY KEY AUTOINCREMENT, AngebotNr INTEGER NOT NULL, Pos INTEGER NOT NULL, ArtNr TEXT NOT NULL,
                                             Menge INTEGER NOT NULL, Einzelpreis REAL NOT NULL, Betrag REAL NOT NULL, Zuschlag REAL NOT NULL);
        CREATE INDEX IF NOT EXISTS Position_Angebot ON Position (AngebotNr);
        """;

    public static readonly (string ArtNr, string Bezeichnung, double Preis, int VE)[] Artikel =
    [
        ("DIN933-M8X40", "Sechskantschraube M8x40", 8.45, 100),
        ("DIN934-M8", "Sechskantmutter M8", 2.15, 200),
        ("DIN125-A8", "Scheibe 8,4", 1.25, 500),
        ("DIN912-M6X20", "Zylinderschraube M6x20", 6.50, 100),
        ("DIN7991-M10X30", "Senkschraube M10x30", 24.00, 50),
        ("ANKER-M12", "Ankerbolzen M12x110", 185.00, 25),
    ];

    static readonly (int KdNr, string Name, string Ort, string Sperrvermerk, double Limit, double Offen)[] Kunden =
    [
        (1001, "Müller GmbH", "Kassel", "", 20000, 1200),
        (1002, "MÜLLER & Sohn KG", "Fulda", "", 10000, 0),
        (1003, "Mueller AG", "Erfurt", "", 50000, 0),
        (1004, "Schraubenhandel Nord", "Kiel", "Zahlungsverzug seit 03/2026", 5000, 4800),
        (1005, "Brandt Metallbau", "Kassel", null, 15000, 300),          // taken over from another system in 2019: no note is NULL, not ''
        (1006, "Hofmann Fördertechnik", "Göttingen", "", 2000, 1900),
        (1007, "Weber Anlagenbau", "Marburg", "", 100000, 0),
    ];

    static readonly int[] KundeJeAngebot = [1001, 1002, 1003, 1007, 1001, 1003, 1007, 1002, 1001, 1007, 1003, 1001];

    // The arithmetic of the desktop application, for the stored quotes only.
    static double Runden(double wert) => Math.Round(wert * 100, MidpointRounding.ToEven) / 100;

    public static void Reset(int extraQuotes = 0)
    {
        using var con = Open();
        Exec(con, "PRAGMA journal_mode=DELETE");
        Exec(con, Schema);
        using var tx = con.BeginTransaction();
        Exec(con, "DELETE FROM Position; DELETE FROM Angebot; DELETE FROM Artikel; DELETE FROM Kunde; DELETE FROM Benutzer; DELETE FROM sqlite_sequence;", tx);
        Exec(con, "INSERT INTO Benutzer VALUES ('anna', 'Sachbearbeitung'), ('bernd', 'Sachbearbeitung'), ('carla', 'Leitung')", tx);
        foreach (var k in Kunden)
            Exec(con, "INSERT INTO Kunde VALUES ($1, $2, $3, $4, $5, $6)", tx, k.KdNr, k.Name, k.Ort, (object)k.Sperrvermerk ?? DBNull.Value, k.Limit, k.Offen);
        foreach (var a in Artikel)
            Exec(con, "INSERT INTO Artikel VALUES ($1, $2, $3, $4)", tx, a.ArtNr, a.Bezeichnung, a.Preis, a.VE);

        var day = new DateTime(2026, 11, 2);
        for (var i = 1; i <= 12 + extraQuotes; i++)
        {
            var kdNr = KundeJeAngebot[(i - 1) % KundeJeAngebot.Length];
            var first = Artikel[i % Artikel.Length];
            var second = Artikel[(i + 2) % Artikel.Length];
            var lines = new[] { (Art: first, Menge: first.VE * (1 + i % 4)), (Art: second, Menge: second.VE * 2) };
            var sum = lines.Sum(l => Runden(l.Menge * l.Art.Preis / 100));
            double prozent = i % 3 == 0 ? 5 : 0;
            var netto = sum - Runden(sum * prozent / 100);
            var mwst = Runden(netto * 19 / 100);
            var datum = day.AddDays((i - 1) % 300);
            var approved = i == 3;
            Exec(con, """
                INSERT INTO Angebot (Nr, KdNr, Datum, GueltigBis, RabattProzent, Netto, MwSt, Brutto, Stueck, Status, AngelegtVon, GeaendertVon, GeaendertAm,
                                     FreigegebenVon, LimitBestaetigtVon, GesperrtVon, GesperrtAm)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $11, $12, $13, '', '', '')
                """, tx, i, kdNr, datum.ToString("yyyy-MM-dd"), datum.AddDays(30).ToString("yyyy-MM-dd"), prozent, Text15(netto), Text15(mwst), Text15(netto + mwst),
                lines.Sum(l => l.Menge), approved ? "freigegeben" : "offen", i % 2 == 0 ? "bernd" : "anna", datum.ToString("yyyy-MM-dd") + " 10:15:00", approved ? "carla" : "");
            for (var p = 0; p < lines.Length; p++)
                Exec(con, "INSERT INTO Position (AngebotNr, Pos, ArtNr, Menge, Einzelpreis, Betrag, Zuschlag) VALUES ($1, $2, $3, $4, $5, $6, 0.0)", tx,
                    i, p + 1, lines[p].Art.ArtNr, lines[p].Menge, lines[p].Art.Preis, Runden(lines[p].Menge * lines[p].Art.Preis / 100));
        }
        tx.Commit();
    }

    // The desktop application writes numbers into its SQL as text with 15 significant digits.
    static double Text15(double value) => double.Parse(value.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    public static void Exec(SqliteConnection con, string sql, SqliteTransaction tx = null, params object[] args)
    {
        using var cmd = con.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (i + 1), args[i]);
        cmd.ExecuteNonQuery();
    }

    public static object Scalar(string sql, params object[] args)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (i + 1), args[i]);
        var value = cmd.ExecuteScalar();
        return value is DBNull ? null : value;
    }

    public static List<object[]> Rows(string sql, params object[] args)
    {
        using var con = Open();
        using var cmd = con.CreateCommand();
        cmd.CommandText = sql;
        for (var i = 0; i < args.Length; i++) cmd.Parameters.AddWithValue("$" + (i + 1), args[i]);
        using var reader = cmd.ExecuteReader();
        var rows = new List<object[]>();
        while (reader.Read())
        {
            var row = new object[reader.FieldCount];
            reader.GetValues(row);
            rows.Add(row);
        }
        return rows;
    }
}
