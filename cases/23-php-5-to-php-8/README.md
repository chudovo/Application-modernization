# Case 23: PHP 5 to PHP 8

A small back office of a shop, written in 2009 for PHP 5: plain `.php` files, the `mysql_*` functions, one
class with a PHP 4 constructor, passwords as `md5()`. And the same application on PHP 8.5.

An application like this does not start on PHP 8 at all, so the first part of the work is obvious: replace every
call that no longer exists until the pages load. This case is about what comes after that. A first port is kept
in the repository. Every page of it loads and looks the same, and ten of the twenty-four scenarios below fail.
Four of the ten are blank pages. The other six are wrong data on a page that looks right: a name, a search
result, a shipping charge, a cent, a rejected order, a number in a JSON feed.

The scenarios drive the application over HTTP, as a browser and the nightly accounting import do. The same file
runs against the old application on PHP 5.6, against the first port, and against the finished version.

| | Before | After |
|---|---|---|
| PHP | 5.6.40, Apache module | 8.5, Apache module |
| Database access | `mysql_query()` with strings glued together | PDO, prepared statements, exceptions |
| Connection character set | whatever the server announced (latin1) | named in the configuration: latin1 in step 1, utf8mb4 in step 2 |
| Text in the tables | UTF-8 bytes in latin1 columns ("MÃ¼ller") | utf8mb4 columns, same bytes |
| Money | floats and `round()` | whole cents, [`Money.php`](after/src/Money.php) |
| Passwords | `md5()` | `password_hash()`, replaced at the next sign-in |
| Warnings | 1 per run in the log, nobody reads it | a warning ends the request; 0 in the log |
| Addresses, HTML, JSON of the import | | unchanged, the JSON byte for byte |
| Database server | MariaDB 10.11 set up as the old server was (latin1) | the same server |

## Layout

```
before/htdocs/         the old application, 375 lines
first-port/htdocs/     the first port: removed functions replaced, nothing else
after/public/          the finished version: the same addresses, thin pages
after/src/             Database, Money, Cart, Auth, Page
database/schema.sql    the tables as they have been since 2009
database/migration/    two checks, the conversion to utf8mb4, the wider password column
tests/ContractTest.php     24 scenarios every version has to pass
tests/SideBySideTest.php   old and new application on one database
tests/MigrationTest.php    the conversion and what its checks are for
tests/RoundingTest.php     150,000 amounts against a table printed by PHP 5.6
tests/HardeningTest.php    what the finished version adds
tests/unit/                the rules without a web server or a database
docker-compose.yml     the database and every version, each on its own port
```

## Run it

You need Docker, PHP 8.2 or newer with `pdo_mysql`, and Composer.

```bash
docker compose up -d --build --wait
cd tests && composer install && php scripts/prepare.php
```

```bash
TARGET=before      vendor/bin/phpunit --bootstrap bootstrap.php --testdox ContractTest.php
TARGET=after-step1 vendor/bin/phpunit --bootstrap bootstrap.php --testdox ContractTest.php
TARGET=after       vendor/bin/phpunit --bootstrap bootstrap.php --testdox ContractTest.php
TARGET=first-port  php scripts/expect.php ContractTest.php 05 06 09 12 13 15 17 18 22 24
```

`expect.php` runs a test file against a version that is known to fail and exits with an error unless it fails in
exactly the listed scenarios. The workflow file
[`case-23-php-5-to-php-8.yml`](../../.github/workflows/case-23-php-5-to-php-8.yml) has the full sequence.

The applications answer on ports 8081 to 8086; sign in with `admin` / `werkstatt`.

## What is verified, and what is not

All numbers are from the build in GitHub Actions: PHP 5.6.40 and PHP 8.5.13 in the official images, MariaDB
10.11 with `character-set-server=latin1`.

| Check | Result |
|---|---|
| 24 scenarios against the old application on PHP 5.6 | 24 / 24 |
| The old files on PHP 8.5, nothing changed | 0 / 24 |
| The same 24 against the first port | 14 / 24 |
| The same 24 against the finished version on the database as it is (step 1) | 24 / 24 |
| The same 24 against the finished version on the converted database (step 2) | 24 / 24 |
| Old application and finished version on one database | 3 / 3 |
| Conversion of the text columns and its checks | 5 / 5 |
| Rounding: 150,000 combinations of amount and discount, two VAT rates each, against PHP 5.6 | all equal |
| Rules without web server or database | 9 / 9 |
| Hardening checks against the finished version / against the old application | 3 / 3 and 0 / 3 |
| Lines in the PHP error log after all scenarios: finished version / first port | 0 / 29 |

Not verified:

- **A real code base.** The old application has 375 lines and 47 calls of functions that no longer exist. A real
  one has hundreds of thousands of lines, a framework from 2008, PEAR packages and extensions nobody maintains.
  Tools such as Rector and PHPCompatibility do the mechanical part there. This case does not run them; the first
  port was made by hand, which gives the same result for the constructs used here.
- **The steps in between.** The jump here is 5.6 to 8.5 in one go. A large application is usually taken through
  7.4 first, where most of what PHP 8 removes is reported as deprecated.
- **The database server.** Both versions use the same MariaDB 10.11. Moving from MySQL 5.x to MySQL 8.4 or to a
  current MariaDB is a separate job with its own list (strict mode, reserved words, `GROUP BY`, authentication).
- **Sessions during the switch.** Whether a user signed in to the old application stays signed in when the new
  one takes over was not tested.
- **CSRF.** Neither version has a token on its forms. Adding one changes what every form sends and was left out
  to keep the contract identical.
- **Load, opcache, memory.** Nothing here measures speed.
- **Text that is valid UTF-8 by accident.** The first migration check finds real latin1 text only if its bytes
  are not valid UTF-8. A value such as the two latin1 characters `Ã¼`, typed on purpose, passes it.

## What does not start

The old files copied onto PHP 8.5 answer every request with status 500 and an empty page. The log has one line
per request: `Call to undefined function mysql_connect()`. Behind it are 47 calls in 375 lines:

| Gone | Since | Calls | Replaced in the first port by |
|---|---|---|---|
| `mysql_connect`, `mysql_query`, … | PHP 7.0 | 37 | `mysqli_*` with the connection as first argument |
| `each()` | PHP 8.0 | 5 | `foreach` |
| `ereg()`, `eregi()` | PHP 7.0 | 2 | `preg_match()` |
| `split()` | PHP 7.0 | 1 | `explode()` |
| `create_function()` | PHP 8.0 | 1 | a closure |
| `get_magic_quotes_gpc()` | PHP 8.0 | 1 | removed with its block |

This part is loud. Every one of these is a fatal error with a file and a line, and a tool finds all of them
without running the code.

## What the first port got wrong

The first port is exactly that table, plus one line that every migration guide recommends:
`mysqli_set_charset($link, 'utf8mb4')`. 53 lines of the old code were replaced by 46. Every page loads.

| # | Scenario | PHP 5.6 | First port on PHP 8.5 |
|---|---|---|---|
| 05 | List of customers | Müller GmbH, Bäckerei Schön | MÃ¼ller GmbH, BÃ¤ckerei SchÃ¶n |
| 06 | Search for `Mül` | Müller GmbH | nothing found |
| 09 | New customer with an e-mail address that exists | "This e-mail address is already registered" | status 500, empty page |
| 12 | Order of 25.00 net | shipping 4,90, total 34,65 | shipping 0,00, total 29,75 |
| 13 | Article at 2.50 with 19 % VAT | total 299,29 | total 299,28 |
| 15 | Order with the discount field left empty | accepted, no discount | "Discount must be a whole number between 1 and 50" |
| 17 | Order with one row without a quantity | the row is left out | status 500, empty page |
| 18 | Order form sent without rows | "Add at least one line" | status 500, empty page |
| 22 | Report of a day without orders | 0 orders, 0,00 | status 500, empty page |
| 24 | JSON for the accounting import | `"goods":3.93`, `"amount":3.3` | `"goods":3.9299999999999997`, `"amount":3.3000000000000003` |

### The six that show no error

**Shipping (12).** The cart is a class in PHP 4 style:

```php
class Cart
{
    var $shipping;
    var $free_from;

    function Cart()                  // a constructor up to PHP 7, an ordinary method in PHP 8
    {
        $this->lines = array();
        $this->shipping = 4.90;
        $this->free_from = 100;
    }
```

PHP 8 no longer calls a method named like its class when an object is created. Nothing reports it: the
properties are declared, so they exist and are `null`. `$net >= null` is true, every order ships free, and the
log has no line about it. PHP 7 printed a deprecation notice for this class. PHP 8 prints nothing.

**Half a cent (13).** `round(2.50 * 1.19, 2)` is 2.98 on PHP 5.6 and still on PHP 8.3, and 2.97 on PHP 8.4
and 8.5. The product is stored as 2.9749999999999996. Older versions rounded it to 15 significant digits first,
got 2.975, and rounded that up. PHP 8.4 removed this step. Of the 450,000 rounded amounts in the comparison
table, 1,805 differ between PHP 5.6 and PHP 8.5. All of them are lower on PHP 8.5, by one cent, or by two where
a discount and VAT are both rounded. The amounts on old invoices cannot be recalculated with the new `round()`.

**The empty discount (15).** The old test was `if ($discount == 0)`. Up to PHP 7, an empty string compared with
a number was converted to 0. In PHP 8 the number is converted to a string, `"" == "0"` is false, and the code
goes on to validate an empty field as a discount.

**The JSON (24).** `json_encode()` of PHP 5 printed floats with 14 significant digits. Since PHP 7.1 it prints
as many as are needed to read the same float back: `3 * 1.10` is `3.3000000000000003` and `3.30 + 0.63` is
`3.9299999999999997`. Whether the import on the other side copes depends on its parser and on what it does
with the digits. The scenario compares byte for byte.

**The names (05, 06).** This one is not about PHP 8. The old `mysql` extension took the character set of the
connection from the server, which announced latin1. The application sent UTF-8 and the server stored each
umlaut as two latin1 characters. Read back the same way, it looked right for fifteen years. The first port
set the connection to utf8mb4, as recommended, and now reads what is really in the table. Without that line it
would have kept working, until the day the database moves to a server whose default is utf8mb4.

New customers saved by the first port are stored correctly. So the table now has both kinds of rows, and no
single setting reads all of them.

### The four blank pages

These are the kind PHP 8 was praised for: mistakes that used to go on quietly now stop the request.

- **09.** `mysql_query()` returned `false` for a duplicate key, and the code checked it. `mysqli` has thrown
  exceptions by default since PHP 8.1. The `if (!$ok)` below the query is never reached.
- **17.** `'' * '12.50'` was 0, and the cart skipped lines worth 0. In PHP 8 it is a `TypeError`.
- **18.** `count(null)` was 0. It is a `TypeError`.
- **22.** `null / 0` was `false` with a warning, and `number_format(false)` printed `0,00`. It is a
  `DivisionByZeroError`.

Each of them is a line in the log, among 25 warnings `Undefined array key` that the same run produces. In each
case the old behaviour was something a user relied on: the message, the skipped row, the report with zeros.

## The finished version

The pages keep their addresses and their HTML. What they did themselves is now in five classes.

Amounts are whole cents:

```php
public static function gross(int $netCents, int $vatPercent): int
{
    return self::divideHalfUp($netCents * (100 + $vatPercent), 100);
}

public static function divideHalfUp(int $numerator, int $denominator): int
{
    return intdiv(2 * $numerator + $denominator, 2 * $denominator);
}
```

That this gives what the shop has been invoicing is not assumed. `before/tools/rounding-table.php` runs on
PHP 5.6 and prints the result of the old formula for every amount from 0.01 to 300.00, five discounts and both
VAT rates. `RoundingTest` compares all 150,000 rows with `Money`. They are equal.

Behaviour that came from loose typing is written down as a decision:

```php
// A row of the form that was left empty. The old code got there by multiplying '' by the price.
if ($typed === '' || $typed === '0') return null;
if (!ctype_digit($typed) || strlen($typed) > 6) return 'Quantity must be a whole number';
```

Three inputs are treated differently on purpose, and the scenarios do not cover them: a quantity of `2 Stk`
(was 2), a quantity of `-1` (was a negative line), a discount of `abc` (was no discount). All three are now
messages.

The JSON keeps its form, including ids as strings, because PDO returns integers where the old extension
returned text:

```php
public static function forJson(int $cents): int|float
{
    return $cents / 100;      // the float nearest to the amount, printed as 3.3 and 249
}
```

A warning ends the request (`set_error_handler` throws). After all scenarios the error log of the finished
version is empty, and the build fails if it is not.

## Moving in two steps

**Step 1: PHP.** The finished version is started with `DB_CHARSET=latin1` and `UPGRADE_PASSWORDS=0` on the
database as it is. It then talks to the database exactly as the old application did. All 24 scenarios pass in
this state, and `SideBySideTest` runs both applications on one database: a customer saved in one reads the same
in the other, an order placed in one shows the same amounts in the other, an account works in both. The old
application can stay as a fallback for as long as needed.

**Step 2: the data.** With the old application stopped:

1. [`01-find-text-that-is-not-utf8.sql`](database/migration/01-find-text-that-is-not-utf8.sql) lists rows that
   something else wrote in real latin1. The test adds one. A server in strict mode then stops the conversion
   halfway, with the columns of the table left as `VARBINARY`. A server without strict mode converts, and
   `Jörg Imports` is stored as `J?rg Imports`.
2. [`02-find-values-that-become-equal.sql`](database/migration/02-find-values-that-become-equal.sql) lists
   values of unique columns that are different bytes today and equal under `utf8mb4_unicode_ci`, such as
   `buero@muller.example` and `buero@müller.example`. With such a pair the conversion stops with a duplicate
   key.
3. [`03-convert-text-to-utf8mb4.sql`](database/migration/03-convert-text-to-utf8mb4.sql) changes each column to
   a binary type and then to utf8mb4. The bytes stay, the label changes; the test compares `HEX()` of every
   value before and after. `ALTER TABLE … CONVERT TO CHARACTER SET` would be wrong here: it keeps the
   characters `Ã¼` and stores them in four bytes.
4. [`04-widen-the-password-column.sql`](database/migration/04-widen-the-password-column.sql), then
   `DB_CHARSET=utf8mb4` and `UPGRADE_PASSWORDS=1`.

Two things change for the users after step 2, and both are meant. A search for `MÜLL` finds Müller GmbH. And
names that begin with an umlaut move in the list: while the database took `Ü` for two characters, Übersee
Handel was sorted next to A, between Ärztehaus and Bäckerei.

After step 2 there is no way back to the old application: it would write umlauts as two characters into
utf8mb4 columns, and it cannot check a password that has been rehashed.

## What the finished version adds

Three checks that the old application fails, each verified against both:

- `order.php?id=0 UNION SELECT … password, login FROM users` showed the stored hash of the administrator in
  the old application. The id is now a bound parameter.
- The `md5` of a password is replaced by `password_hash()` at the next successful sign-in, the only moment the
  application has the password in clear text.
- Signing in gives a new session number, and the cookie is `HttpOnly` and `SameSite=Lax`.

Write-up: [English](https://legacymodernizationhub.com/cases/php-5-to-php-8-migration/),
[Deutsch](https://legacy-modernisierung.de/fallbeispiele/php-5-zu-php-8-migration/).
