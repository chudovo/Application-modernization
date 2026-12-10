# Case 22: Stored procedures to application code

A shop whose business logic lives in T-SQL. The application is a thin layer that calls five stored procedures;
prices, discounts, tax, stock, the credit limit and the order number are decided inside SQL Server. That is how
a great many systems of the 2000s were built, and it is why they are hard to test, hard to review and tied to
one database engine.

This case moves the logic into C#. Three versions, and one contract of 22 scenarios that does not know where
the logic lives:

| | Stored procedures | First port | Code |
|---|---|---|---|
| Where the rules are | T-SQL, `database/procedures.sql` | C# with EF Core, written procedure by procedure | C#: `Pricing.cs` for the rules, `CodeOrderDesk.cs` for the statements |
| Rights of the application login | `EXECUTE` on five procedures, no table | rights on tables | rights on tables, no `DELETE`, of a product only the stock |
| Contract, 22 scenarios | 22 | 13 | 22 |
| Round trips for an order with five lines | 1 | 12 | 4 |
| 300 orders one after the other, per order | 1.88 ms | 8.78 ms | 2.21 ms |
| Report over 40,000 orders | 28 ms | 653 ms | 26 ms |
| Rules testable without a database | no | no | yes: 32 tests in 53 ms |

The second half of the case is the way from the first column to the third on a running system: rights, the
time in which procedure and code serve requests side by side, finding callers nobody knew about, and dropping
the procedures.

## Layout

```
database/schema.sql              tables and the login of the application; the same before and after
database/procedures.sql          the business logic as it was: five procedures and a table type
database/other-callers.sql       a procedure of another system that calls usp_CancelOrder
database/migration/01..03        grant rights on tables, find who still calls, drop the procedures
common/Shop.Contracts/           IOrderDesk: what the rest of the application sees of ordering
before/Shop.Before/              the old data access layer: one procedure call per method
attempt/Shop.Attempt/            the first port: the procedures rewritten with EF Core
after/Shop/                      Pricing.cs (rules, no database) and CodeOrderDesk.cs (statements)
tests/Shop.Tests/                the contract, the rules, the transition, measurements
```

## What T-SQL did without being asked

The contract is written against the procedures first. Nine of its scenarios describe behaviour that nobody
decided on. It follows from how T-SQL rounds, compares, locks and treats NULL, and it is on invoices and in
reports today:

| Scenario | In the procedure this was |
|---|---|
| 04 Half a cent is rounded up: tax on 1.50 is 0.29 | `ROUND(x, 2)` rounds a half away from zero |
| 05 A customer stored as `'de'` pays tax like `'DE'` | `IF @Country = 'DE'` under the collation `SQL_Latin1_General_CP1_CI_AS` |
| 12 A customer without open orders is not held to the credit limit | `SUM` over no rows is NULL, and `IF NULL + @Total > @Limit` is not true |
| 14 A reference longer than 20 characters is stored cut to 20 | a `varchar(20)` parameter cuts its argument without an error |
| 15 The time of an order is the local time of the database server | `GETDATE()` |
| 16 Thirty orders at once for the last ten pieces: ten are accepted | `UPDATE ... SET Stock = Stock - @q WHERE Stock >= @q`, one statement |
| 17 Twenty orders of one customer at once against the credit limit: six fit, six are accepted | `SELECT ... FROM Customers WITH (UPDLOCK, HOLDLOCK)` |
| 18 Thirty orders at once get thirty numbers without a gap | `UPDATE OrderNumbers SET @n = LastNumber = LastNumber + 1` |
| 21 The report shows the average number of pieces as a whole number | `AVG` over an `int` column is an `int` |

Scenario 12 is most likely a bug of many years ago: somebody forgot `ISNULL`. By now it is how the shop works,
and the first order of every customer goes through whatever the limit says.

## The first port

`attempt/Shop.Attempt/FirstPortOrderDesk.cs` is the procedure read line by line and written again in C# with
EF Core: load the customer, load each product, check the stock, compute, `SaveChanges`. Every statement of the
procedure has its counterpart, the whole order is still one transaction, and a review of the two side by side
finds nothing missing.

```csharp
var net = Math.Round(line.Quantity * product.UnitPrice * (100 - discount) / 100, 2);
var tax = customer.Country == "DE" ? Math.Round(net * product.TaxPercent / 100, 2) : 0m;
product.Stock -= line.Quantity;
...
var open = await db.Orders.Where(o => o.CustomerId == customerId && o.Status == "open").SumAsync(o => o.Total);
if (open + order.Total > customer.CreditLimit) return new PlaceResult(Codes.CreditLimit, 0);
```

13 of 22 scenarios pass. The nine that fail, with what CI recorded:

| Scenario | What the first port does |
|---|---|
| 04 Rounding | Tax on 1.50 at 19 % is 0.28 instead of 0.29. `Math.Round` rounds a half to the even neighbour. |
| 05 Country | The customer stored as `'de'` pays no tax at all: 0.00 instead of 19.00. `==` on strings compares case. |
| 12 Credit limit, first order | Refused with code 5. `SumAsync` returns 0 where the procedure had NULL, so the port "fixes" the rule without anybody having decided that. |
| 14 Long reference | An exception: `String or binary data would be truncated in table 'Orders', column 'Reference'`. |
| 15 Time | The order is 3,600 seconds away from the clock of the database server: `DateTime.UtcNow` next to rows written with `GETDATE()` in Berlin. |
| 16 Stock under load | 30 orders accepted for 10 pieces. The stock column says 8. |
| 17 Credit limit under load | 20 of 20 orders accepted: 2,400 open against a limit of 1,000. |
| 18 Order numbers under load | Thirty orders share 2 numbers. |
| 21 Report | The average is 2.5 where every report so far said 2, and the rows are grouped in the memory of the application. |

Only scenario 14 ends in an error. The other eight return a plausible result, and a click through the screens
finds nothing wrong.

## The finished version

The rules are functions without a database (`after/Shop/Pricing.cs`). Each one says where T-SQL and C# disagree
by default and which side it takes:

```csharp
public static decimal Money(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

public static bool IsDomestic(string country) => string.Equals(country.TrimEnd(), "DE", StringComparison.OrdinalIgnoreCase);

// No open orders: the procedure compared NULL with the limit and accepted. Kept, and said out loud.
public static bool ExceedsCreditLimit(decimal? openTotal, decimal orderTotal, decimal limit) =>
    openTotal is { } open && open + orderTotal > limit;
```

The old credit rule is kept on purpose. A migration that changes behaviour and platform in one step cannot be
tested against the old system any more, and whether the first order should be limited is a question for the
people who own the credit rules. It is now one line with a name and a test, which is the first time it can be
discussed at all.

What stays SQL is what only the database can do in one step (`after/Shop/CodeOrderDesk.cs`). The order is two
commands in one transaction. The first reads everything the rules need and locks the customer row the way the
procedure did. The second writes:

```sql
UPDATE p SET Stock = p.Stock - l.Quantity
FROM dbo.Products p
JOIN OPENJSON(@priced) WITH (ProductId int, Quantity int) l ON l.ProductId = p.Id
WHERE p.Stock >= l.Quantity;
IF @@ROWCOUNT <> @lineCount BEGIN SELECT 0 AS OrderId; RETURN; END

DECLARE @now datetime = GETDATE(), @number int;
UPDATE dbo.OrderNumbers SET @number = LastNumber = LastNumber + 1 WHERE Year = YEAR(@now);
```

"Is there enough, and if so take it" stays one statement. The time stays the clock of the database server,
because every existing row has it and three application servers have three clocks. The report stays a query:
moving logic out of a procedure does not mean moving rows into the application.

Not everything became C#, and the result is not free:

- An order is 4 round trips instead of 1 (begin, read, write, commit). On one machine that is 2.21 ms instead of
  1.88 ms per order. With a network between application and database every round trip costs the latency of
  that network, and the locks on the customer and the counter are held across them.
- The application login has rights on tables now. They are granted narrowly, but a procedure was the tighter
  boundary.

## The transition

A system with procedures is not switched in one night. For a while some requests go through the procedure and
some through the code, on the same tables.

1. **`01-grant-table-rights.sql`.** Before it, the new code fails on its first statement with error 229
   (`The SELECT permission was denied on the object 'Customers'`). After it, the login can read and write
   what the statements need. It still cannot delete an order, change a price or raise a credit limit.
2. **Both at once.** Forty orders at once for ten pieces, twenty through the procedure and twenty through the
   code: ten are accepted (in CI four by the procedure, six by the code), the stock is 0, and the credit limit
   holds in the same way. This works because the code takes the same locks in the same order as the procedure.
3. **The first port in the same position** breaks the procedure too. In ten rounds of the same test more than ten
   pieces were sold in 7 rounds, 23 in the worst; 78 orders got a number another order has; and 222 of 400
   requests ended as deadlock victims (error 1205), 117 of them calls of the old procedure. The port writes the
   same rows in another order. A canary release of such a port damages the requests that do not go through it.
4. **`02-who-still-calls.sql`.** `sys.dm_exec_procedure_stats` counts calls: three orders through the old layer
   show as 3, five more through the new one leave it at 3. `sys.sql_expression_dependencies` finds a caller
   inside the database that the application team did not know: `usp_WarehouseReturn`, a procedure of the
   warehouse system, calls `usp_CancelOrder`.
5. **`03-drop-procedures.sql`.** `DROP PROCEDURE` does not check who calls the procedure. After a plain drop,
   `usp_WarehouseReturn` still exists and fails when it runs: error 2812, `Could not find stored procedure
   'dbo.usp_CancelOrder'`. The script looks first and refuses with error 50001 while a caller is left. When the
   caller is gone, it drops five procedures and the table type, and the contract runs on a database without a
   single procedure. An instance of the old release that was forgotten somewhere gets error 2812 from then on,
   not a wrong result.

## Run it

You need the .NET 10 SDK and Docker. The server has to run on a local time that is not UTC, as the server of
such a shop does; scenario 15 checks it.

```
docker run -d --name shop-sql -e ACCEPT_EULA=Y -e MSSQL_SA_PASSWORD=Local_dev_only_1 -e TZ=Europe/Berlin \
  -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest

dotnet test tests/Shop.Tests --filter "Category!=FirstPort"
tests/expect-first-port.sh
```

The tests create their databases themselves (`Shop_procedures`, `Shop_first_port`, `Shop_code`, ...). Another
server: set `SHOP_SQLSERVER` to a connection string of an administrator.

## What is verified, and what is not

All numbers are from the CI run of 10 December 2026 (SQL Server 2022 CU28 Developer Edition in a Linux
container on a GitHub runner, collation `SQL_Latin1_General_CP1_CI_AS`, server time UTC+1, .NET 10).

| Check | Result |
|---|---|
| Contract of 22 scenarios, stored procedures | 22 / 22 |
| Contract of 22 scenarios, code, on a database without procedures | 22 / 22 |
| Contract of 22 scenarios, first port (a job of its own) | 13 / 22 |
| The rules without a database | 32 / 32 in 53 ms |
| The transition: rights, side by side, callers, dropping | 7 / 7 |
| Measurements | 3 / 3 |

| | Stored procedures | First port | Code |
|---|---|---|---|
| Round trips for an order with five lines | 1 | 12 | 4 |
| 300 orders with five lines, one after the other | 565 ms | 2,632 ms | 664 ms |
| Report over 40,000 orders and 80,000 lines, median of five | 28 ms | 653 ms | 26 ms |
| Days of the report that differ from the procedure | | 222 of 362 | 0 |

The failures of the first port under load (scenarios 16, 17, 18 and step 3 of the transition) are races. They
failed in CI and in every local run; the counts differ from run to run.

Not verified:

- **A network.** Application and database ran on one machine. The price of four round trips instead of one
  grows with the latency between them, and nothing here measures that.
- **Real procedures.** Five procedures with about 150 lines of T-SQL. Systems of this kind have hundreds, with
  cursors, temporary tables, dynamic SQL and procedures that call procedures five levels deep. The traps are
  the same; the amount of work is not.
- **Callers outside the database.** The script finds a procedure that calls a procedure. It does not see SQL
  Server Agent jobs, reports, linked servers, other databases or an Excel sheet with a connection of its own.
  The call counters are lost on a restart. A procedure that runs once a quarter needs a quarter of watching.
- **Triggers, views and functions.** Only procedures moved. Logic in triggers is a different migration: it runs
  for every writer, including the ones nobody knows.
- **Another database engine.** The code still sends T-SQL (`OPENJSON`, `UPDLOCK`, `GETDATE()`). It is closer to
  a move to PostgreSQL than the procedures were, because the rules no longer have to be translated, and
  [case 11](../11-sql-server-to-postgresql/) shows what the statements would meet there.
- **Daylight saving time and the turn of the year.** The order time and the year in the order number come
  from the database clock in both versions. No scenario runs at 2:30 on the last Sunday of October.
- **Deadlocks in the finished version.** Orders with several lines that name the same products in a different
  order can deadlock, in the procedure and in the code alike. The tests under load use one line per order.
- **An ORM in the finished version.** It uses plain `SqlCommand`. The same statements can be sent through
  EF Core (`ExecuteSqlAsync`, `ExecuteUpdateAsync`); that was not built.

## Write-up

- English: https://legacymodernizationhub.com/cases/stored-procedures-to-application-code/
- German: https://legacy-modernisierung.de/fallbeispiele/stored-procedures-in-anwendungscode-verlagern/
