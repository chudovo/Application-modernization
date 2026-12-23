using System.Net;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;

// One browser: its own cookies, the page it has open, and the form on that page as the user has filled it in.
// It does not run scripts. Where the page offers no button, it sends the request the button would have sent.
public sealed class WebDesk : IDesk
{
    readonly HttpClient http;
    readonly Uri root;
    IHtmlDocument page;
    Uri address;
    HttpStatusCode status;
    Dictionary<string, string> typed = new();

    public long LastBytes { get; private set; }

    public WebDesk(string url)
    {
        root = new Uri(url.TrimEnd('/') + "/");
        http = new HttpClient(new HttpClientHandler { CookieContainer = new CookieContainer(), AllowAutoRedirect = true }) { Timeout = TimeSpan.FromSeconds(60) };
    }

    void Get(string path) => Read(http.GetAsync(new Uri(root, path)).Result);

    void Read(HttpResponseMessage response)
    {
        var bytes = response.Content.ReadAsByteArrayAsync().Result;
        LastBytes = bytes.Length;
        status = response.StatusCode;
        address = response.RequestMessage.RequestUri;
        if ((int)status >= 500) throw new InvalidOperationException($"{address.PathAndQuery}: HTTP {(int)status}");
        page = new HtmlParser().ParseDocument(System.Text.Encoding.UTF8.GetString(bytes));
        typed = new();
    }

    string Text(string id) => page.GetElementById(id)?.TextContent.Trim() ?? "";

    // What the browser would send for the form: every field with its value, then what the user typed over it.
    List<KeyValuePair<string, string>> Fields(IElement form)
    {
        var fields = new List<KeyValuePair<string, string>>();
        foreach (var element in form.QuerySelectorAll("input, select"))
        {
            var name = element.GetAttribute("name");
            if (string.IsNullOrEmpty(name)) continue;
            if (typed.ContainsKey(name)) continue;
            if (element is IHtmlSelectElement select) fields.Add(new(name, select.Value ?? ""));
            else fields.Add(new(name, element.GetAttribute("value") ?? ""));
        }
        fields.AddRange(typed);
        return fields;
    }

    void Post(string formId, string handler, params (string Name, string Value)[] extra)
    {
        var form = page.GetElementById(formId) ?? throw new InvalidOperationException($"no form {formId} on {address.PathAndQuery}");
        var fields = Fields(form);
        fields.AddRange(extra.Select(e => new KeyValuePair<string, string>(e.Name, e.Value)));
        var target = new UriBuilder(address) { Query = handler == null ? "" : "handler=" + handler }.Uri;
        Read(http.PostAsync(target, new FormUrlEncodedContent(fields)).Result);
    }

    public string Login(string user)
    {
        Get("Anmeldung");
        typed["Benutzer"] = user;
        Post("anmeldung", null);
        return Text("meldung");
    }

    public Listing List(string search = "")
    {
        Get("?suche=" + Uri.EscapeDataString(search));
        var rows = page.QuerySelectorAll("#angebote tbody tr").Select(r => r.QuerySelectorAll("td").Select(c => c.TextContent.Trim()).ToArray())
            .Select(c => new ListRow(c[0], c[1], c[2], c[3], c[4], c[5])).ToList();
        return new Listing(Text("anzahl"), rows);
    }

    public void New() => Get("Angebot");

    public string Open(int nr)
    {
        Get("Angebot/" + nr);
        return page.GetElementById("angebot") == null ? Text("meldung") : "";
    }

    public Screen Look()
    {
        var customer = (page.QuerySelector("select[name=KdNr]") as IHtmlSelectElement)?.SelectedOptions.FirstOrDefault()?.Text.Trim() ?? "";
        string Value(string name) => page.QuerySelector($"input[name={name}]")?.GetAttribute("value") ?? "";
        var lines = page.QuerySelectorAll("#positionen tbody tr").Select(r => r.QuerySelectorAll("td").Select(c => c.TextContent.Trim()).ToArray())
            .Select(c => new Line(c[0], c[1], c[2], c[3], c[4], c[5])).ToList();
        return new Screen(customer, Value("Rabatt"), Value("GueltigBis"), lines, Text("netto"), Text("mwst"), Text("brutto"), Text("status"), Text("hinweis"),
            Offers("speichern"), Offers("freigeben"));
    }

    bool Offers(string buttonId) => page.GetElementById(buttonId) is { } button && !button.HasAttribute("disabled");

    public void Customer(string name)
    {
        var option = page.QuerySelectorAll("select[name=KdNr] option").FirstOrDefault(o => o.TextContent.Trim() == name)
            ?? throw new InvalidOperationException("no entry " + name);
        typed["KdNr"] = option.GetAttribute("value");
    }

    public string AddLine(string artNr, string menge)
    {
        typed["NeuArtNr"] = artNr;
        typed["NeuMenge"] = menge;
        Post("angebot", "Hinzufuegen");
        return Text("meldung") != "" ? Text("meldung") : Text("hinweis") != "" && !Offers("hinzufuegen") ? Text("hinweis") : "";
    }

    public void Discount(string text) => typed["Rabatt"] = text;

    public void ValidUntil(string text) => typed["GueltigBis"] = text;

    public Saved Save(bool? answer = null)
    {
        Post("angebot", "Speichern");
        var question = Text("frage");
        if (question != "" && answer == true) Post("angebot", "Speichern", ("Bestaetigt", "ja"));
        var message = Text("meldung");
        var saved = Regex.Match(message, @"Angebot Nr\. (\d+) gespeichert");
        return new Saved(saved.Success, saved.Success ? int.Parse(saved.Groups[1].Value) : 0, message != "" ? message : Text("hinweis"), question);
    }

    public Approval Approve()
    {
        var offered = Offers("freigeben");
        Post("angebot", "Freigeben");
        return new Approval(offered, Text("meldung") != "" ? Text("meldung") : Text("hinweis"));
    }

    public void Leave() => Get("");

    public void Dispose() => http.Dispose();
}
