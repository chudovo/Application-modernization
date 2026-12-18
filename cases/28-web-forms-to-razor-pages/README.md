# Case 28: ASP.NET Web Forms to Razor Pages

A supplier administration for a purchasing department, written with ASP.NET Web Forms on .NET Framework 4.8, and
the same application as Razor Pages on .NET 10. It has what such an application usually has: a master page with
one form around everything, a `GridView` with paging and sorting, a form with validators, a list that fills
another list, buttons in a toolbar, a CSV export for Excel. It is a German application.

Web Forms has no successor that takes the same pages. The markup is rewritten, the code-behind is rewritten, and
the framework underneath did a number of things that no line of the old code mentions. The question of this case
is how to find those before the users do.

Twenty-four tests drive a real browser (Chromium, through Playwright). They click what a user clicks and read
what a user reads, and they do not know which framework drew the page. The same test files run against the Web
Forms application under IIS Express on Windows, against a first Razor Pages port that is kept in the repository,
and against the finished version on Linux.

| | Before | After |
|---|---|---|
| Framework | ASP.NET Web Forms, .NET Framework 4.8 | ASP.NET Core Razor Pages, .NET 10 |
| Host | IIS / IIS Express, Windows | Kestrel, any OS |
| Page | `.aspx` with server controls, code-behind with event handlers | `.cshtml` with tag helpers, page model with handlers |
| State between clicks | view state, in a hidden field of 3,928 characters on the list page | the address: filter, column, direction, page |
| Forms on a page | one, around everything, with `DefaultButton` | one per thing a user can submit |
| Validation | validator controls, in the browser and on the server | data annotations and a model binder, on the server |
| Values a list may take | whatever the page rendered ("event validation") | checked against the rule, in code |
| Addresses | `/Suppliers.aspx`, `/SupplierEdit.aspx?id=7` | `/Suppliers`, `/Suppliers/Edit/7`, the old ones redirect |

## Layout

```
before/src/Purchasing.Web/      the Web Forms application: Site.Master, three pages, code-behind
first-port/src/Purchasing.Web/  the first Razor Pages port
after/src/Purchasing.Web/       the finished Razor Pages application
e2e/tests/                      the 24 browser tests, shared by all three
e2e/first-port.js               runs the tests against the first port and prints what a user of it would see
e2e/records.js                  measurements: page sizes, what a click sends, two requests the framework refuses
```

All three versions keep their data in memory (`Data/Store.cs`, the same file three times). It stands in for the
database: the case is about the web layer. Each version has one address the tests call to put the 37 suppliers
back before every test; it is switched on by a setting and is not part of the original application.

## Run it

The new versions and the tests need the .NET 10 SDK and Node 22:

```bash
dotnet run --project after/src/Purchasing.Web --urls http://localhost:5080
```

```bash
cd e2e && npm ci && npx playwright install chromium && npx playwright test && node records.js
```

```bash
dotnet run --project first-port/src/Purchasing.Web --urls http://localhost:5082
```

```bash
cd e2e && FIRST_PORT_URL=http://localhost:5082 node first-port.js
```

The old application needs Windows with IIS Express. Build it with `dotnet build before/src/Purchasing.Web`, then:

```bash
"C:\Program Files\IIS Express\iisexpress.exe" /path:<full path to before\src\Purchasing.Web> /port:5080 /clr:v4.0
```

The tests talk to `http://localhost:5080` unless `APP_URL` says otherwise.

## What is verified, and what is not

All numbers are from the build in GitHub Actions
([run 50270301237](https://github.com/chudovo/application-modernization/actions/runs/50270301237)): the old
application on Windows Server 2025 with .NET Framework 4.8.1 under IIS Express, the new ones on Ubuntu with
.NET 10, Chromium in both.

| Check | Result |
|---|---|
| 24 browser tests against Web Forms | 24 / 24 |
| The same 24 against the finished Razor Pages application | 24 / 24 |
| The same 24 against the first port | 16 / 24 |

Not verified:

- **Blazor.** This case ports to Razor Pages only. See "Why Razor Pages" below; no Blazor version was built.
- **Running both side by side.** A real Web Forms application has hundreds of pages and is moved a few at a time,
  with a proxy in front that sends each address to the old or the new application
  ([case 06](../06-strangler-fig/) shows the proxy). Sign-in and session then have to be shared between the two.
  This case replaces three pages in one go and shows none of that.
- **Sign-in.** The application has no users and no roles. Forms authentication to cookie authentication is in
  [case 08](../08-aspnet-mvc5-to-aspnet-core-mvc/), session state in [case 14](../14-session-state-to-redis/).
- **A database.** The store is a list in memory. `SqlDataSource`, `ObjectDataSource` and typed datasets, which
  carry a large part of many Web Forms applications, do not appear.
- **Other server controls.** `UpdatePanel` and the rest of ASP.NET AJAX, `Wizard`, `FileUpload`, user controls,
  third-party grids. Each has its own replacement and its own surprises.
- **Validation in the browser.** The old validators also run as script and stop a submit before it is sent. The
  new version validates on the server only. The tests see the same messages either way.
- **How it looks, and other browsers.** No screenshots are compared. Chromium only.

## The first port

`first-port/` is the application translated page by page, the way a developer translates pages they can see: an
`.aspx` becomes a `.cshtml`, a text box becomes an `<input asp-for>`, a validator becomes an attribute, an event handler
becomes a page handler with the same lines in it, `ViewState["Id"]` becomes a hidden field. Paging, sorting and the
filter became links with a query string, the usual way in Razor Pages. Two things known from
[case 08](../08-aspnet-mvc5-to-aspnet-core-mvc/) were done from the start: the culture is fixed to de-DE, and
the Windows-1252 code page is registered, without which the export answers with an error.

It builds without a warning, and on a first click-through it looks and answers like the old one. Sixteen of the
24 tests pass. What a user sees in the other eight, as printed by `first-port.js`:

| | What the user does | Web Forms | First port |
|---|---|---|---|
| E05 | Changes the phone number, presses Enter | "Lieferant L-10002 gespeichert." | "Lieferant L-10002 gesperrt." The supplier is blocked, the phone number is not stored. |
| E08 | Sends rating A for a supplier that may not have it | error page, nothing stored | "Lieferant L-10005 gespeichert." The list shows A. |
| E04 | Types a limit of `750.50` | "Das Bestelllimit muss ein Betrag zwischen 0 und 100.000 sein." | "gespeichert". The list shows 75.050,00 €. |
| E07 | Changes the phone number of a blocked supplier, saves | saved, limit and IBAN unchanged | "Bitte geben Sie das Bestelllimit an." The field it names is greyed out. Nothing can be saved for this supplier. |
| L06 | Filters, sorts, goes to page 2, blocks a supplier there | stays on page 2 of 15 filtered suppliers | lands on page 1 of all 37, filter and order gone |
| E09 | Chooses a product group on an empty form | the subgroups change | the subgroups change, and "Bitte geben Sie den Namen an." appears |
| L09 | Exports the list | 38 lines ending in CR LF | 38 lines ending in LF, otherwise the same bytes |
| U01 | Opens a bookmark, `/Suppliers.aspx` | the list | 404 |

Only the last one is an error status. The first three store something the user did not ask for and answer with a
success message.

Each of the eight has the same shape: Web Forms did something that the old code never asked for, so there was no
line to translate.

### One form, and a default button

A Web Forms page is one `<form>`. The toolbar with "Sperren" and "Löschen", the fields and "Speichern" are all in
it, and one attribute says what Enter means:

```aspx
<asp:Panel ID="pnlForm" runat="server" DefaultButton="btnSave" CssClass="form">
```

The first port kept the one form and gave every button its handler. `DefaultButton` has no counterpart, and HTML
has its own rule: Enter presses the first submit button of the form. That is "Sperren", at the top of the page.
The request goes to `/Suppliers/Edit?handler=Block`.

The finished version has two forms. The buttons that do not save are in their own, and the first submit button of
the form with the fields is "Speichern". No script is involved.

### View state remembered disabled fields

Limit and bank details of a blocked supplier are frozen: the page sets `txtLimit.Enabled = false`. A browser does
not send a disabled field. Web Forms did not notice, because on a postback every control gets its value back from
view state first, and the save handler read `txtLimit.Text` as always.

In the first port the field is missing from the request, the limit is required, and the form of a blocked supplier
can no longer be saved. The finished version writes the rule down where it can be read:

```csharp
private void KeepFrozenFields(Supplier? stored)
{
    if (stored == null || !stored.Blocked) return;
    Input.CreditLimit = stored.CreditLimit;
    Input.Iban = stored.Iban;
    ModelState.Remove("Input.CreditLimit");
    ModelState.Remove("Input.Iban");
}
```

### Event validation was the only check

Rating A is for suppliers that are not blocked and have bank details on record. The old page enforces this by
offering only B and C to everyone else. Nothing on the server checks it, and nothing had to: Web Forms signs the
list of values it rendered into a hidden field, `__EVENTVALIDATION`, and refuses a postback with any other value.
`records.js` sends one: status 500, "Invalid postback or callback argument".

Nobody wrote that check, so nobody ported it. The first port stores the A. The finished version asks the same
function that fills the list:

```csharp
if (!Catalog.RatingsFor(stored).Contains(Input.Rating))
    ModelState.AddModelError("Input.Rating", "Diese Einstufung ist für den Lieferanten nicht zulässig.");
```

Every drop-down list and every radio button list of a Web Forms application is protected this way, and in each one
the question is whether the list was a convenience or a permission.

### View state remembered where the user was

Filter, column, direction and page number of the old list live in view state and in the grid's control state. Every
click posts them back, so every handler knows them, including the one for "Sperren" in a row.

The first port put them into the address, and its links carry them. The form behind "Sperren" does not, and the
handler ends with `return RedirectToPage();` as the generated pages do. In the finished version every link and
every form on the list carries all four values. That is also the one place where the new application does more
than the old: a filtered, sorted list has an address and can be bookmarked or sent to a colleague.

### A postback that validated nothing

`AutoPostBack="true"` on the product group posts the page so that the server can fill the subgroups. Validators do
not run on it. In Razor Pages the same request binds the whole form, and binding validates. The finished handler
clears the result and renders the page:

```csharp
// Was AutoPostBack with CausesValidation="false": fill the subgroups, keep what was typed, complain about nothing.
public IActionResult OnPostCategory(int? id)
```

### Amounts, line ends, addresses

- **`750.50`.** The old `RangeValidator` with `Type="Currency"` accepts groups of three digits separated by
  points, a comma and up to two decimals, and nothing else. The decimal binder of ASP.NET Core takes the point for
  a thousands separator. This is the difference [case 08](../08-aspnet-mvc5-to-aspnet-core-mvc/) found in MVC 5,
  and it is back because the validator was translated into `[Range]`, which only sees the number afterwards.
  [`GermanAmountModelBinder`](after/src/Purchasing.Web/Infrastructure/GermanAmountModelBinder.cs) reads amounts
  the old way.
- **Line ends.** `StringBuilder.AppendLine()` ends a line with the line break of the operating system. The export
  goes to Excel and to an import job, and the application now runs on Linux. The finished version writes `\r\n`.
- **Addresses.** [`OldAddresses`](after/src/Purchasing.Web/Infrastructure/OldAddresses.cs) answers the three
  `.aspx` addresses with a permanent redirect, in any letter case, as IIS did.

## What translated without surprises

- the list itself: paging, sorting the German way (`Österle` after `Nordpack`, not after `Zeller`), search, the filter that applies when chosen
- required fields, the e-mail pattern, the messages and their summary
- the check for two people editing the same supplier: `ViewState["Version"]` became a hidden field
- the supplier number: a read-only text box whose value the old save handler never read, so the port does not
  either, and a request that sends another number changes nothing in any of the three versions
- the confirmation before deleting, and "Abbrechen" on an invalid form
- messages after a redirect: `Session["Message"]` became `TempData`
- amounts and dates in the list and in the export: `{0:C}` and `{0:d}` give the same characters under de-DE on
  .NET Framework on Windows and on .NET 10 on Linux

## What changed on purpose

- **Markup in a field.** Web Forms refuses any form value that looks like HTML. A name typed as
  `Bergmann <b>& Söhne</b> KG` gets an error page: status 500, "A potentially dangerous Request.Form value was
  detected". The new version stores it and shows it as text, not in bold. A purchasing department that has a
  supplier called "R&D <Nord>" can now enter it.
- **A refused list value** is a message on the form instead of an error page.
- **What a click sends.** Measured by `records.js`:

| | Web Forms | Razor Pages |
|---|---|---|
| List page, ten of 37 suppliers | 12,523 bytes, of which 3,928 view state and 684 event validation | 11,169 bytes |
| Click on page 2 | POST, about 5,100 bytes sent | GET, nothing sent, the address shows the page |
| Supplier form | 11,309 bytes, of which 812 view state and 664 event validation | 4,966 bytes |
| Saving the form | about 2,100 bytes sent | 476 bytes sent |

The two Web Forms request sizes vary by a few bytes from run to run (5,079 and 5,101, 2,148 and 2,132 in two
builds), because the encoded view state differs. This is a small grid with view state at its default. The numbers
say how the two models differ, not how large a real page gets.

## Why Razor Pages

A Web Forms page is a form that posts to itself and is drawn again by the server. Razor Pages is the same model
with the machinery visible: one file for the markup, one class with a method per request. The tests above could
be kept word for word, because the browser still gets whole pages.

Blazor is the framework closest to Web Forms in another respect: components with state and event handlers. For an
application that leans on that, with many user controls and pages that change piece by piece, it can be the
better target. It moves the state either into a connection per user that the server has to hold, or into the
browser, and both change how the application is operated. That is a larger decision than a port, and this case
does not make it.

## A note on the old application's project file

`before/` uses an SDK-style project file targeting `net48`, so the code-behind builds with `dotnet build` on any
OS. The `.aspx` and `.master` files are compiled by ASP.NET on first request, under IIS or IIS Express only.
The code-behind classes declare their controls by hand, which Visual Studio otherwise does in a
`.designer.cs` file.
