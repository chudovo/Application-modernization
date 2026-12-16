# Case 26: Python 2 to Python 3

The back office of a small warehouse, written for Python 2.7 with the standard library only: a WSGI
application, a SQLite file, pickle files, three export files that other systems read, a nightly job. And the
same application on Python 3.15.

Python 2 code does not start on Python 3, and `2to3` fixes most of what stops it: `print`, `except X, e`,
`has_key`, the renamed modules. This case is about what is left after that. A first port is kept in the
repository: the output of `2to3` and eight lines changed by hand, until every page answered 200 for a developer
who walked through it. Fifteen of the twenty-six scenarios below fail against it. Four of the fifteen answer
with status 500. The other eleven answer with a success code and something else than before: half a box, a
cent, a matchcode, a column order, a file with its last bytes missing, a customer called `MÃ¼ller`.

The scenarios drive the application over HTTP. The same file runs against the old application on Python 2.7,
against the first port, and against the finished version. Every version starts each scenario from the same
data directory, and that directory is written by the old application on Python 2.7: the data of a migration
is always older than the new code.

| | Before | After |
|---|---|---|
| Python | 2.7.18 | 3.15 |
| Text | byte strings everywhere, UTF-8 by habit | `str` inside, bytes at the edge, one module decodes and encodes ([`web.py`](after/stockroom/web.py)) |
| `/` between whole numbers | floor division | `//` where a whole number is meant |
| Rounding of half a cent | `round()`, away from zero | integer arithmetic, half a cent goes up |
| `None` in comparisons and sorts | smaller than everything, silently | written out as a rule |
| Column order of the CSV export | whatever a `dict` returned | a tuple in the code |
| Pickle files | protocol 2, byte strings | the same in step 1, so that both versions read each other's files |
| Things inherited from the interpreter | nowhere written down | [`legacy.py`](after/stockroom/legacy.py), 8 functions, each compared with Python 2.7 |
| Addresses, JSON, the three export files | | unchanged, the files byte for byte |

## Layout

```
before/                the old application, Python 2.7
  stockroom/           WSGI application: items, customers, orders, holds, exports
  nightly_catalog.py   nightly job
  tools/seed.py        writes the data every version starts from
  tools/rounding_table.py   prints what the interpreter computes, for 1.1 million inputs
first-port/            output of 2to3 plus first-port.patch
first-port.patch       the 8 lines changed by hand after 2to3
after/                 the finished version, Python 3.15
  stockroom/legacy.py  what Python 2 did without being asked, as rules
  stockroom/web.py     the only place where bytes become text
tests/
  test_contract.py     26 scenarios over HTTP, for every version
  test_smoke.py        the walk of a developer: every page, status only
  test_nightly.py      the nightly job, five runs
  test_side_by_side.py the old application and the new one hand the data to and fro
  test_rounding.py     the rules against tables printed by Python 2.7 and Python 3.15
  unit/                the rules without a server
  expect.py            runs tests that are expected to fail and checks which ones did
tools/                 2to3 in a container, rebuild of the first port, the old files on Python 3
```

## Run it

Docker and Python 3.10 or newer on the host; nothing to install with pip.

```
tests/prepare.sh                       # the old application writes .data/seed
docker compose up -d --wait            # before :8101, first-port :8102, after :8103
cd tests
python -m unittest discover -v -s unit

TARGET=before     python -m unittest -v test_contract
TARGET=after      python -m unittest -v test_contract
TARGET=first-port python expect.py test_contract 02 04 05 07 09 12 14 15 17 19 20 21 23 24 26

TARGET=after      python -m unittest -v test_nightly
python -m unittest -v test_side_by_side

docker compose exec -T before     python tools/rounding_table.py > rounding-py27.txt
docker compose exec -T first-port python tools/rounding_table.py > rounding-py3.txt
python -m unittest -v test_rounding
```

`expect.py` ends with code 0 only if exactly the listed scenarios fail. The build uses it, so it turns red when
the first port stops failing the way this page says.

## What is verified, and what is not

All numbers are from the [build](../../.github/workflows/case-26-python-2-to-python-3.yml) on GitHub Actions
(run CI_RUN, Python 2.7.18 and Python CI_PY3 in the official images).

| | Python 2.7 | First port | Finished version |
|---|---|---|---|
| Contract, 26 scenarios | 26 of 26 | 11 of 26 | 26 of 26 |
| The walk of a developer | passes | passes | passes |
| Nightly job, different files in 5 runs | 1 | 5 | 1 |
| Data handed to and fro with the old application, 6 tests | | 0 of 6 | 6 of 6 |
| Requests answered with status 500 during all tests | 0 | CI_FAULTS | 0 |

- The old files on Python 3 without a change: `python run.py` ends with a `SyntaxError`; 7 of the 12 files are
  not valid Python 3.
- `2to3` (from Python 3.12, the last version that ships it) changes 53 lines. Its output starts and answers
  every request with status 500.
- The build rebuilds the first port from `before/` with `2to3` and the patch and compares it with
  `first-port/`: they are identical.
- Rules without a server: 9 of 9.
- The discount rule of the finished version equals `int(round(net * percent / 100.0))` on Python 2.7 in all
  500,000 combinations of a net amount up to 100.00 and a percentage up to 50. The old formula on Python 3
  differs in 7,750 of them, always by one cent less discount.
- The text of a stock value equals `'%s' % (stock * price)` on Python 2.7 in all 602,000 combinations of up to
  300 pieces and a price up to 20.00. The old formula on Python 3 differs in 155,083 of them.

Not verified:

- **A real code base.** The application has CI_LINES_BEFORE lines and no dependency outside the standard library. A real
  one has a framework and libraries of which some never got a Python 3 release, and C extensions. Finding
  replacements for those is often the larger part of the work and is not shown here.
- **`six`, `future`, `modernize`.** The usual way for a large code base is one that runs on both interpreters
  for a while. Here the port is a cut from 2.7 to 3.15. None of these tools was run.
- **Other databases and drivers.** SQLite with `text_factory = str` is one way a Python 2 application handled
  text. MySQLdb, psycopg2 or cx_Oracle with their own settings behave differently.
- **Step 2 of the data.** The pickle files and the matchcodes stay as Python 2 wrote them. Converting them is
  described below and not implemented.
- **Windows.** Everything ran on Linux. On Windows before Python 3.15, `open()` without an encoding uses the
  code page of the system; that difference is not shown.
- **Performance, memory, load.**
- **Pickle as a format.** `pickle.load` runs code from the file. The files here are written by the application
  itself; the case keeps the format because the old application needs it, not because it is a good one.

## What does not start

Seven of the twelve files stop Python 3 at the first `raise NotFound, 'No such item'` or `print 'text'`. That
is the loud part, and `2to3` handles it: 53 lines, among them 15 `raise` and `except` statements, 14 imports
(implicit relative ones, `urlparse`, `cPickle`, `StringIO`), 4 `print` statements, and `has_key`, `unicode`,
`long`, `<>`, `map`, `filter` and an octal `0755`.

What `2to3` does not know is which strings are text and which are bytes. Its output starts and answers every
request, `/health` included, with status 500: `write() argument must be a bytes instance`. Eight lines by hand
followed, one error message at a time ([`first-port.patch`](first-port.patch)):

```diff
-    return [out]
+    return [out.encode("utf-8")]
-            form = urllib.parse.parse_qs(body)
+            form = urllib.parse.parse_qs(body.decode("utf-8"))
-        found.sort(lambda a, b: cmp(a['name'].lower(), b['name'].lower()))
+        found.sort(key=lambda c: c['name'].lower())
-    log = open(db.path('deliveries.csv'), 'ab')
+    log = open(db.path('deliveries.csv'), 'a')
-    hold = pickle.load(open(path, 'rb'))
+    hold = pickle.load(open(path, 'rb'), encoding='latin1')
```

Each of them is the fix the error message asks for, and the answer one finds first. After them the walk in
[`test_smoke.py`](tests/test_smoke.py) passes: every page, a new customer, an order, a delivery, a hold, the
three exports, all with status 200 or 201.

## What the first port got wrong

| Scenario | Python 2.7 | First port on Python 3.15 |
|---|---|---|
| 02 Item with 30 pieces, 12 to a box | 2 boxes and 6 loose | 2.5 boxes and 6 loose |
| 04 Matchcode of a new customer | `BäCKEREI ÖSTERLE`, `WEIß & GROß` | `BÄCKEREI ÖSTERLE`, `WEISS & GROSS` |
| 05 Search for "mül" | Müller GmbH | nothing found |
| 07 Name of 30 characters and 33 bytes | refused, status 400 | saved, status 201 |
| 09 Customers sorted by last order | those who never ordered first | status 500 |
| 12 Discount of 5 % on 2.50 | 13 cents | 12 cents |
| 14 Quantity "five" | status 400 and a message | status 500 |
| 15 More than the stock | status 409 and a message | status 500 |
| 17 Order of a customer without a credit limit | waits for approval | status 500 |
| 19 Header of `stock.csv` | `sku,per_box,name,value,stock` | `sku,name,stock,per_box,value` |
| 20 Value of 3 pieces at 1.10 | `3.3` | `3.3000000000000003` |
| 21 Records of `customers.txt` | 4 records of 66 bytes | 66, 68, 66 bytes, the fourth cut off |
| 23 Line in the goods received file | `D-400,12,Ersatz für Rücksendung` | `b'D-400',b'12',b'Ersatz f\xc3\xbcr R\xc3\xbccksendung'` |
| 24 Last bytes of the three export files | a line feed | 2, 5 and 2 bytes missing |
| 26 Hold saved by the old system | Müller GmbH | MÃ¼ller GmbH |

### The eleven that answer with a success code

**Half a box (02).** `row['stock'] / row['per_box']`. Between two whole numbers `/` was floor division in
Python 2 and is true division in Python 3. `2to3` leaves it alone: it cannot know which of the two was meant.

**One cent (12).** `int(round(net * percent / 100.0))`. Python 2 rounds a half away from zero, Python 3 to the
even neighbour: 12.5 becomes 13 there and 12 here. Only exact halves are affected, which is why it is rare:
7,750 of 500,000 combinations, and each of them gives the customer one cent less discount.

**The matchcode (04, 05).** `name.upper()`. In the old application the name is a byte string, and upper-casing
bytes changes a to z only: `Müller` becomes `MüLLER`. In Python 3 the name is text and becomes `MÜLLER`, and
`Weiß` becomes `WEISS`, one character longer. Both are more correct, and both break things: the matchcode is
stored with every customer, so a search for "mül" now looks for `MÜL%` among rows that say `MüLLER`, and it
is printed on delivery notes that other people type from.

**The length (07).** `len(name) > 30` counted bytes and now counts characters. The limit exists because the
name field of the label printer file is 30 bytes wide. The message always said "characters".

**The column order (19).** The header of `stock.csv` is `line.keys()` of a dict. Python 2 returned the five
keys in an order that followed from their hash values, the same on every run; the accounting import was set up
with it and takes the columns by position. Since Python 3.7 a dict returns keys in the order they were
written.

**The value (20).** `'%s' % (stock * price)`. `str()` of a float gave 12 significant digits in Python 2 and
gives the shortest text that reads back as the same float in Python 3. 3 × 1.1 is `3.3` there and
`3.3000000000000003` here. 155,083 of 602,000 combinations of stock and price differ.

**The record width (21).** `'%-30s' % name` pads to 30 bytes in Python 2 and to 30 characters in Python 3,
which are 31 bytes after encoding if the name has one umlaut. The label printer cuts by position.

**The missing bytes (24).** This one comes from a line added by hand. The response was a `str`, the server
wanted bytes, so the port encodes it in the `return`. The line above still computes `Content-Length` from the
`str`. A client reads as many bytes as the header says: the file is short by one byte for every umlaut in it.
JSON responses are not affected, because `json.dumps` escapes everything outside ASCII.

**`b'…'` in a file (23).** `unicode(value).encode('utf-8')` was the way to give text to the `csv` module of
Python 2. `2to3` turns it into `str(value).encode('utf-8')`, which is bytes, and `csv` of Python 3 writes
bytes the way `repr()` shows them. Opening the file in text mode, one of the eight lines, made this possible.

**`MÃ¼ller` (26).** A pickle written by Python 2 contains byte strings. `pickle.load` of Python 3 decodes them
as ASCII and fails on the first umlaut, and on every `datetime` of the year 2026 as well, because its packed
form contains a byte above 127. `encoding='latin1'` is the documented way to load such a `datetime`, and it
is what the port does. It also decodes the UTF-8 bytes of every name as Latin-1.

**The nightly file.** Not one of the 26, because it needs a new process for every run. The job prints the tags
of each item with `','.join(set(...))`, and the upload after it skips the transfer when the checksum is the
one of the night before. Python 2 gave the same order every night. Python 3 seeds the hash of strings anew
for every process: 5 different files in 5 runs with unchanged data.

### The four that answer with status 500

Three causes. `sort(key=lambda c: c['last_order'])` with dates that are missing (09) and
`total > customer['credit_limit_cents']` for a customer without a limit (17): Python 2 found `None` smaller
than anything, Python 3 raises a `TypeError`. And `e.message` (14, 15): the attribute is gone, so the handler
that turned a refusal into status 400 or 409 with a message now fails itself, and every refusal of the
application is a 500 with an empty body.

Python 3 is right in all three. But the sales office calls the customers who never ordered from the top of
that list, and treats "no limit entered" as "ask the manager".

## The finished version

Text is `str` everywhere inside the application. [`web.py`](after/stockroom/web.py) decodes the request and
encodes the response, and takes `Content-Length` from the bytes it sends:

```python
payload = out.encode('utf-8') if isinstance(out, str) else out
start_response(status, [('Content-Type', content_type), ('Content-Length', str(len(payload)))])
return [payload]
```

Everything the old application inherited from its interpreter is in
[`legacy.py`](after/stockroom/legacy.py), as functions with a name and a reason:

```python
_ASCII_UPPER = str.maketrans(string.ascii_lowercase, string.ascii_uppercase)

def matchcode(name: str) -> str:
    """Python 2 upper-cased a byte string, which changes a to z and nothing else."""
    return name.strip(string.whitespace).translate(_ASCII_UPPER)

def discount_cents(net_cents: int, percent: int) -> int:
    """Half a cent goes up, as round() of Python 2 did."""
    return (net_cents * percent + 50) // 100

def above_limit(total_cents: int, credit_limit_cents: int | None) -> bool:
    """Python 2 found every number greater than None."""
    return credit_limit_cents is None or total_cents > credit_limit_cents
```

The file for the label printer is built from bytes, because its layout is defined in bytes:

```python
records.append(b'%06d%b%b%010d\n' % (
    row['id'], legacy.field(row['name'], 30), legacy.field(row['city'], 20),
    row['credit_limit_cents'] or 0))
```

The column order of `stock.csv` is a tuple with a comment that says where the order came from. The nightly job
sorts the tags.

Two things differ from the old application on purpose. The tags in the nightly file are in alphabetical order,
which is not the order Python 2 had, so the web shop receives the whole catalogue once after the switch. And
a credit limit that is not a number is refused with "Credit limit must be a whole number"; the old
application answered with the text of the Python exception.

## Moving in two steps

**Step 1 changes the interpreter and leaves the data alone.** This is the state in the repository. The
database file, the matchcodes in it and the pickle files stay as they are, and the finished version writes
them the way Python 2 did:

```python
PROTOCOL = 2    # the newest protocol Python 2.7 reads; the default of Python 3 is 5

hold = {
    b'customer': customer['name'].encode('utf-8'),
    b'created': datetime.datetime.now().replace(microsecond=0),
    b'lines': [(sku.encode('utf-8'), qty)],
}
...
hold = pickle.load(f, encoding='bytes')      # and .decode('utf-8') on what comes out
```

[`test_side_by_side.py`](tests/test_side_by_side.py) hands the data directory from one version to the other
and back: a customer saved by one is found by the other under the same matchcode, a hold saved by one opens
in the other, the three export files are equal byte for byte after the same actions. So the old application
remains a way back for as long as step 1 lasts.

The first port fails all six. The old application cannot open a hold it saved (`unsupported pickle protocol:
5`), does not find its customers, and it reads the old holds as `MÃ¼ller`.

**Step 2 changes the data and is not in the repository.** Once the old application is switched off for good:
the holds become JSON files, and the matchcodes are recomputed with a real upper-case, together with everyone
who keeps a copy of them. After that a search for `MÜL` finds Müller GmbH, which it never did, and there is
no way back to Python 2.

Write-up: [English](https://legacymodernizationhub.com/cases/python-2-to-python-3-migration/),
[Deutsch](https://legacy-modernisierung.de/fallbeispiele/python-2-zu-python-3-migration/).
