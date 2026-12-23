# Case 31: VB.NET WinForms to ASP.NET Core

A quote desk for a fastener wholesaler as a Windows Forms application in Visual Basic on .NET Framework 4.8, and
the same desk as an ASP.NET Core application on .NET 10 that works on the same database. The desktop application
is the kind that began in Visual Basic 6 and was carried over: a module of global variables, the rules in the
`Click` handlers of the buttons, a message box in the middle of saving, SQL put together from strings, a record
lock in a column. It is a German application.

A desktop application has one user per process, one set of regional settings per machine and a window that
exists until somebody closes it. None of that is written in the code, and a web server offers none of it. The
language adds its own share: Visual Basic rounds, divides and compares differently from C#, and the lines look
the same in both. The question of this case is how to find all of that before the users do.

Thirty checks sign in, open a quote, type, press buttons and read what is shown. They are written against an
interface and do not know what is on the other side. One implementation starts the desktop application in a
process of its own and operates its forms; the other sends what a browser sends. The same checks run against the
desktop application on Windows, against a first port that is kept in the repository, and against the finished
web application.

| | Before | After |
|---|---|---|
| Application | Windows Forms, Visual Basic, .NET Framework 4.8 | ASP.NET Core Razor Pages, C#, .NET 10 |
| Runs | on every workplace, each with its own connection to the database | on a server, Windows or Linux |
| Who is signed in | a global variable of the process | a cookie of the browser |
| State of a quote being edited | fields of the form | the form in the page; the server keeps nothing between two clicks |
| Rules | in the `Click` handlers; who may do what is a disabled button | in the request handlers, checked on every request |
| A question to the user | `MsgBox` in the middle of saving | a page with the question, the answer in the next request |
| Two people, one quote | a lock column, set when the window opens, cleared when it closes | the desk's lock is respected; a stale page is refused when it saves |
| Numbers and dates | the regional settings of the workplace | `de-DE`, named in the code |
| Arithmetic | `CLng`, `/` and `Short` as Visual Basic defines them | the same results, written out in C# |
| List | every quote loaded, filtered in memory | 50 per page, filtered in the query |

## Layout

```
before/Angebote/          the desktop application: three forms, five modules, 575 lines of Visual Basic
harness/DeskHost/         loads the desktop application into a process and operates its forms; not part of the application
first-port/Angebote.Web/  the first port: every form a page, every handler translated line by line
after/Angebote.Web/       the finished web application
contract/Checks.cs        the 30 checks, shared by all three
contract/IDesk.cs         what a check can do: sign in, open, type, save, approve, leave
contract/WinFormsDesk.cs  ... by operating the forms of the desktop application
contract/WebDesk.cs       ... by sending requests
contract/SideBySide.cs    six checks with the desktop application and the web application on one database
contract/Arithmetic.cs    10,000 random quote lines through the three sets of rounding rules
contract/Volume.cs        the list with 20,000 quotes
```

The database is a SQLite file, so that the case runs without a server; the original would use SQL Server or an
Access file on a share. All three versions read and write the same tables, and the finished version adds nothing
to them.

One change was made to the desktop application to make it testable. It called `MsgBox` wherever it had
something to say or to ask. Now every call goes through `Dialoge.vb`, where a test can answer in place of a
person. Everything else is as it was. `DeskHost` sets the regional settings of its process to German, as they
are on the workplaces; the build machine is set to English.

## Run it

The desktop application needs Windows with .NET Framework 4.8 and the .NET 10 SDK:

```powershell
dotnet build harness/DeskHost -c Release
dotnet build contract -c Release
$env:ANGEBOTE_DB = "$PWD\angebote.db"
$env:DESK_HOST = "$PWD\harness\DeskHost\bin\Release\net48\DeskHost.exe"
dotnet contract/bin/Release/net10.0/Contract.dll contract winforms      # 30 of 30
```

The web applications run anywhere:

```bash
export ANGEBOTE_DB=$PWD/angebote.db
dotnet run --project after/Angebote.Web -c Release --urls http://localhost:5080 &
APP_URL=http://localhost:5080 dotnet run --project contract -c Release -- contract web       # 30 of 30

dotnet run --project first-port/Angebote.Web -c Release --urls http://localhost:5082 &
APP_URL=http://localhost:5082 dotnet run --project contract -c Release -- contract web       # 12 of 30
```

With the finished version running and the two variables for the desktop application set, on Windows:

```powershell
dotnet contract/bin/Release/net10.0/Contract.dll side-by-side     # 6 of 6
dotnet contract/bin/Release/net10.0/Contract.dll arithmetic       # 10,000 of 10,000 identical
```

## Results

From the build of this repository (run 51304375715: Windows Server 2025, .NET Framework 4.8.1, .NET SDK 10.0.405;
the web applications a second time on Ubuntu).

| Check | Result |
|---|---|
| Contract, desktop application | 30 / 30 |
| Contract, first port | 12 / 30, on Windows and on Linux |
| Contract, finished web application | 30 / 30, on Windows and on Linux |
| Desktop application and finished web application on one database | 6 / 6 |
| 10,000 random quote lines, desktop arithmetic against finished version | 10,000 identical to the last bit |
| The same against the arithmetic of the first port | 6,777 with a different gross amount |

The build is green only if the first port fails exactly the eighteen checks listed below.

## The first port: 12 of 30

The first port does what a first port does. `frmAngebot` became a page, `Form_Load` became `OnGet`, each
`Click` handler a handler of the page, and every line of Visual Basic the C# line that looks the same. It
compiles without a warning, and one person clicking through it sees a working application. Twelve checks pass:
the list, opening, saving, the messages for a missing quantity or a blocked customer.

Eighteen fail. None of them is an error page.

### What the language did (5)

```vb
Runden = CLng(wert * 100) / 100          ' modRechnen
If menge / ve < 0.5 Then                 ' surcharge below half a packing unit
If art("ArtNr") = Trim(txtArtNr.Text)    ' Option Compare Text is set for the project
Dim stueck As Short                      ' was Integer in Visual Basic 6
If vermerk <> "" Then                    ' vermerk is Nothing when the column is NULL
```

| Check | Desktop application | First port |
|---|---|---|
| K1 | `CLng` rounds, a half to the even neighbour: 5.92, 8.45, 5.38 | `(long)` cuts off: 5.91, 8.44, 5.37 |
| K2 | `30 / 50` is 0.6: no surcharge | `30 / 50` is 0: surcharge of 3.50 on every quantity below a full unit |
| K3 | `din912-m6x20` finds DIN912-M6X20 | "Artikel din912-m6x20 nicht gefunden." |
| K4 | 40,000 pieces overflow the `Short`: an error message, nothing saved | `stueck += (short)...` wraps around: saved |
| K5 | `Nothing <> ""` is false: a customer with NULL in the block note gets a quote | `null != ""` is true: "Kunde gesperrt:" with nothing after the colon |

The comment above `Runden` says "kaufmännisch", commercial rounding. It is not: `CLng` rounds to even, and the
amounts are `Double`, so 100 pieces at 8.45 per hundred are 844.9999999999999 hundredths before rounding. Every
quote of the last fifteen years was computed this way. The finished version computes the same, and says so.

### What the regional settings of the workplace did (3)

| Check | Desktop application | First port |
|---|---|---|
| C1 | a discount typed as `2,5` is 2.5 % | `double.Parse("2,5")` on a server set to English is 25, which is within the allowed 0 to 25: saved with 25 % |
| C2 | `03.04.2027` is the third of April | the fourth of March |
| C3 | 5.503,75 and 22.01.2027 | 5,503.75 and 1/22/2027 |

### What a disabled button did (3)

The desktop application has no line that says a clerk may not approve. It has
`btnFreigeben.Enabled = IstLeitung() And ...`. The first port renders the button only when it would have been
enabled, which is the same thing for a mouse and not for a request.

| Check | Desktop application | First port |
|---|---|---|
| R1 | a clerk finds the button disabled | the request without the button approves the quote, in the clerk's name |
| R2 | the head of sales approves | `Rolle == "LEITUNG"` is false, the table says "Leitung": nobody is offered the button |
| R3 | an approved quote opens read-only for a clerk | the request saves |

### What a message box did (2)

```vb
If kunde("OffenePosten") + brutto > kunde("Kreditlimit") Then
    If Not Frage("Der Kunde hat offene Posten von ... Trotzdem speichern?") Then Exit Sub
    bestaetigt = Benutzer
End If
```

A server has nobody to ask in the middle of a method. The first port left a `TODO` there. D1: the quote over
the credit limit is saved without the question. D2: the column that records who accepted the risk stays empty.

### What one process per workplace did (4)

`Benutzer` is a global variable, and the lines of the quote on screen are fields of the form. A page model
lives for one request, so the first port made the fields `static` "because otherwise the lines are gone after
the next click". With one user that works.

| Check | Desktop application | First port |
|---|---|---|
| S1 | anna's quote is recorded as anna's | bernd signed in after her: recorded as bernd's |
| S2 | each window has its own lines | anna saves her quote with the line bernd has just added to his |
| L1 | two people, one quote: the second window is read-only | both are the same user to the program, both save |
| L2 | closing the window clears the lock | a page is never closed: the quote stays locked by anna until somebody clears the column |

### What filtering in memory did (1)

F1: `InStr` under `Option Compare Text` finds "Müller GmbH" and "MÜLLER & Sohn KG" for `müller`.
`string.Contains` finds neither.

### How much money

The contract shows that a difference exists. For how often, 10,000 random quote lines (1 to 2,999 pieces, prices
from 0.40 to 249.99 per hundred, five packing units, eight discounts) went through the functions of the desktop
application, called in its own process, and through the two C# versions.

| | Same gross amount as the desktop application |
|---|---|
| Finished version | 10,000 of 10,000, every `Double` identical to the last bit |
| First port | 3,223 of 10,000 |

Of the 6,777 differences of the first port, 6,492 are one to three cents; the line amount differs in 4,766
lines, the surcharge in 285. The largest difference is 4.16 EUR, and all of them together come to 1,064.34 EUR on
a gross total of 21,120,911.31 EUR.

## The finished version

**The arithmetic is written out** (`Rechnen.cs`): `Math.Round(wert * 100, MidpointRounding.ToEven) / 100`,
`(double)menge / ve`, and the limit of 32,767 pieces as a rule with a message instead of an overflow.

**The culture is named** (`Deutsch.cs`). Amounts, dates, the comparison of article numbers and the search use
`de-DE` whatever the server is set to. The search runs in the query through a function registered on the
connection, with the comparison `InStr` used.

**Who is signed in is in the browser's cookie**, and the page model has no static field. The lines of a quote
being edited travel with the form: hidden fields with the id of a stored line, or the article and quantity of a
new one. The price never comes from the form.

**Every handler checks who is asking** before it does anything. The buttons are still left out for those who
may not press them, as a courtesy.

**The question is a page.** Saving over the credit limit returns the form with the question and a button
"Ja, speichern"; the confirmed request is checked again from the beginning.

**No lock is taken when a page opens.** The page carries a hash of the quote as it was shown, and saving
compares it inside the transaction that writes: of two overlapping changes the first is saved and the second is
told who was faster. The lock column is still read, because the desktop application still sets it.

## Both applications at once

A desktop application with forty workplaces is not replaced on a Monday. Six checks run one desktop workplace
and one browser on the same database:

| | |
|---|---|
| P1 | A quote open on a workplace cannot be saved from the browser; the page says who has it. |
| P2 | A page loaded before a workplace changed the quote cannot overwrite the change. |
| P3 | What the browser saved is what the workplace opens, and the workplace can save again. |
| P4 | The same six lines, discount and date typed into both store the same row, number for number. |
| P5 | A quote created in the browser is in the list of the workplace with the same amounts. |
| P6 | A known difference: a discount typed as `1.5` is 15 % on the workplace and is refused in the browser. |

P4 needed one more thing. The desktop application writes numbers into its SQL as text, and Visual Basic gives a
`Double` 15 significant digits there; .NET 10 prints 17 when it has to. The finished version stores what the
desktop application would have stored (`WieVb` in `Daten.cs`).

P6 is the desktop application reading the point as a thousands separator. That one was not carried over. The
web application answers "Rabatt ist keine Zahl."

## 20,000 quotes

| | List | Search for "fulda" |
|---|---|---|
| Desktop application | 20,000 rows loaded and shown in 634 ms | reload and filter: 3,334 found in 715 ms |
| First port | one page of 20,000 rows, 3,285,135 bytes, 400 ms | 0 found |
| Finished version | 50 rows, 9,340 bytes, 5 ms | 3,334 found, first page 9,739 bytes, 52 ms |

Times are from one run on a build machine, with the database on the local disk. On a workplace the file is on a
share, and the 20,000 rows cross the network.

## What is verified, and what is not

Verified by the build: everything in the tables above, on Windows with the real .NET Framework and its Visual
Basic runtime for the desktop application, and on Windows and Linux for the web applications.

Not verified:

- **Visual Basic 6.** The desktop application is Visual Basic .NET on .NET Framework 4.8, written the way
  upgraded VB6 code looks. No VB6 program was compiled or run, and nothing here covers ActiveX controls, COM
  components, `On Error Resume Next`, DAO or ADO recordsets, or the VB6 upgrade itself.
- **A person at the screen.** The forms are created and shown, text is set and buttons are pressed through the
  WinForms API in the same process. That executes the handlers, and it respects a disabled button. It is not a
  mouse and a keyboard: tab order, keyboard shortcuts, `KeyPress` filters, focus events, modal dialogs other
  than the message boxes, and how any of it looks were not tested. Nor was the web application tested in a
  browser; the checks send requests and read HTML, and no script runs.
- **The database a real application has.** SQLite stands in. Locking, isolation and collation behave differently
  on SQL Server, and an Access file on a share has problems of its own that this case does not show.
- **A lock left by a workplace that crashed.** The desktop application has that problem today; the web
  application shows since when a quote has been locked and by whom, and leaves the clearing to a person, as before.
- **Sign-in.** Both applications ask for a name and no password. Windows authentication, single sign-on and
  what the roles look like in a directory are outside the case.
- **Printing, exports to Excel, scanners, local files, the registry**: everything a desktop application does
  with the machine it runs on.
- **A real code base.** Three forms and 575 lines. Data binding, `DataSet`s with adapters, third-party grids,
  MDI, user controls and inherited forms are not in it. The first port was written by hand; no conversion tool
  was tried.
- **The search on every name.** `InStr` on .NET Framework compares with the rules of Windows, the finished
  version with ICU. The two agree on the names tested here. Whether they agree on every character, ß for example, was not compared.
- **Load.** One user at a time, apart from the checks with two.

## Write-up

- English: https://legacymodernizationhub.com/cases/winforms-to-web-application-migration/
- German: https://legacy-modernisierung.de/fallbeispiele/winforms-zu-webanwendung-migration/
