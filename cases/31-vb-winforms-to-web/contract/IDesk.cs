// What a person at the application can do and see. The checks are written against this and nothing else;
// one implementation opens the forms of the desktop application, the other sends what a browser sends.

public record Line(string ArtNr, string Bezeichnung, string Menge, string Preis, string Betrag, string Zuschlag);

public record Screen(string Kunde, string Rabatt, string GueltigBis, IReadOnlyList<Line> Lines, string Netto, string MwSt, string Brutto,
                     string Status, string Hinweis, bool CanSave, bool CanApprove);

public record Saved(bool Ok, int Nr, string Message, string Question);

public record Approval(bool Offered, string Message);

public record ListRow(string Nr, string Datum, string Kunde, string Ort, string Brutto, string Status);

public record Listing(string Count, IReadOnlyList<ListRow> Rows);

public interface IDesk : IDisposable
{
    /// <summary>Signs in. Returns the message the application shows, or "" when it lets the user in.</summary>
    string Login(string user);

    Listing List(string search = "");

    void New();

    /// <summary>Opens a quote by its number. Returns the message the application shows, or "".</summary>
    string Open(int nr);

    Screen Look();

    void Customer(string name);

    /// <summary>Adds a line. Returns the message the application shows, or "".</summary>
    string AddLine(string artNr, string menge);

    void Discount(string text);

    void ValidUntil(string text);

    /// <summary>
    /// Saves. If the application asks a question, <paramref name="answer"/> is the answer.
    /// Where the application does not offer saving, a desktop user is stuck; a web user can still send the request,
    /// and the web implementation does.
    /// </summary>
    Saved Save(bool? answer = null);

    /// <summary>Approves, with the same rule as Save for an application that does not offer it.</summary>
    Approval Approve();

    /// <summary>Leaves the quote without saving: closes the window, or goes back to the list.</summary>
    void Leave();
}
