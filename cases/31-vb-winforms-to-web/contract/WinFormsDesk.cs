using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;

// One workplace: one process with the desktop application in it (harness/DeskHost).
public sealed class WinFormsDesk : IDesk
{
    readonly Process process;

    public WinFormsDesk()
    {
        var host = Environment.GetEnvironmentVariable("DESK_HOST") ?? throw new InvalidOperationException("DESK_HOST is not set");
        var runner = Environment.GetEnvironmentVariable("DESK_RUNNER");      // "mono" where there is no Windows
        var info = new ProcessStartInfo
        {
            FileName = runner ?? host,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
            StandardOutputEncoding = Encoding.UTF8,
            StandardInputEncoding = new UTF8Encoding(false),
        };
        if (runner != null) info.ArgumentList.Add(host);
        process = Process.Start(info);
    }

    public string Call(params string[] fields)
    {
        var (ok, text) = Send(fields);
        if (!ok) throw new InvalidOperationException($"{string.Join(" ", fields)}: {text}");
        return text;
    }

    (bool Ok, string Text) Send(params string[] fields)
    {
        process.StandardInput.Write(string.Join("\t", fields.Select(Escape)) + "\n");
        process.StandardInput.Flush();
        var line = process.StandardOutput.ReadLine() ?? throw new InvalidOperationException("the desktop application has ended");
        var tab = line.IndexOf('\t');
        return (line.StartsWith("ok"), Unescape(tab < 0 ? "" : line[(tab + 1)..]));
    }

    // Message boxes since the last look: (questions, messages).
    (string Question, string Message) Dialogs()
    {
        var shown = Call("dialogs").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        return (string.Join(" ", shown.Where(s => s.StartsWith("F:")).Select(s => s[2..])),
                string.Join(" ", shown.Where(s => s.StartsWith("M:")).Select(s => s[2..])));
    }

    public string Login(string user)
    {
        Call("show", "frmAnmeldung");
        Call("set", "frmAnmeldung", "txtBenutzer", user);
        Call("click", "frmAnmeldung", "btnOK");
        var message = Dialogs().Message;
        if (message != "") return message;
        Call("show", "frmHaupt");
        return "";
    }

    public Listing List(string search = "")
    {
        Call("click", "frmHaupt", "btnAktualisieren");
        Call("set", "frmHaupt", "txtSuche", search);
        var rows = Call("rows", "frmHaupt", "lvAngebote").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(r => r.Split('|')).Select(c => new ListRow(c[0], c[1], c[2], c[3], c[4], c[5])).ToList();
        return new Listing(Call("get", "frmHaupt", "lblAnzahl"), rows);
    }

    public void New() => Call("click", "frmHaupt", "btnNeu");

    public string Open(int nr)
    {
        Call("set", "frmHaupt", "txtNr", nr.ToString());
        Call("click", "frmHaupt", "btnOeffnen");
        return Dialogs().Message;
    }

    public Screen Look()
    {
        string Get(string control) => Call("get", "frmAngebot", control);
        var lines = Call("rows", "frmAngebot", "lvPositionen").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(r => r.Split('|')).Select(c => new Line(c[0], c[1], c[2], c[3], c[4], c[5])).ToList();
        return new Screen(Get("cboKunde"), Get("txtRabatt"), Get("txtGueltigBis"), lines, Get("lblNetto"), Get("lblMwSt"), Get("lblBrutto"),
            Get("lblStatus"), Get("lblHinweis"), Call("enabled", "frmAngebot", "btnSpeichern") == "true", Call("enabled", "frmAngebot", "btnFreigeben") == "true");
    }

    public void Customer(string name) => Call("set", "frmAngebot", "cboKunde", name);

    public string AddLine(string artNr, string menge)
    {
        Call("set", "frmAngebot", "txtArtNr", artNr);
        Call("set", "frmAngebot", "txtMenge", menge);
        var (ok, text) = Send("click", "frmAngebot", "btnHinzufuegen");
        if (!ok && text == "disabled") return Call("get", "frmAngebot", "lblHinweis");
        if (!ok) throw new InvalidOperationException(text);
        return Dialogs().Message;
    }

    public void Discount(string text) => Call("set", "frmAngebot", "txtRabatt", text);

    public void ValidUntil(string text) => Call("set", "frmAngebot", "txtGueltigBis", text);

    public Saved Save(bool? answer = null)
    {
        if (answer != null) Call("answer", answer.Value ? "yes" : "no");
        var (ok, text) = Send("click", "frmAngebot", "btnSpeichern");
        if (!ok && text == "disabled") return new Saved(false, 0, Call("get", "frmAngebot", "lblHinweis"), "");
        if (!ok) throw new InvalidOperationException(text);
        var (question, message) = Dialogs();
        var saved = Regex.Match(message, @"Angebot Nr\. (\d+) gespeichert");
        return new Saved(saved.Success, saved.Success ? int.Parse(saved.Groups[1].Value) : 0, message, question);
    }

    public Approval Approve()
    {
        var (ok, text) = Send("click", "frmAngebot", "btnFreigeben");
        if (!ok && text == "disabled") return new Approval(false, Call("get", "frmAngebot", "lblHinweis"));
        if (!ok) throw new InvalidOperationException(text);
        return new Approval(true, Dialogs().Message);
    }

    public void Leave() => Call("close", "frmAngebot");

    public void Dispose()
    {
        try
        {
            // Switching the computer off without closing the windows would leave the locks behind; a user closes them.
            while (Send("close", "frmAngebot").Ok) { }
            Send("exit");
            if (!process.WaitForExit(5000)) process.Kill();
        }
        catch { try { process.Kill(); } catch { } }
        process.Dispose();
    }

    static string Escape(string s) => (s ?? "").Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n");

    static string Unescape(string s)
    {
        var b = new StringBuilder();
        for (var i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length) { i++; b.Append(s[i] == 'n' ? '\n' : s[i] == 't' ? '\t' : s[i]); }
            else b.Append(s[i]);
        }
        return b.ToString();
    }
}
