# Case 25: Oracle to PostgreSQL, the differences that do not raise an error

The data access code of a wholesale order desk, written for Oracle, with two PL/SQL procedures, and the same code for
PostgreSQL with the data copied across. Eighteen checks describe what the application does with its data. Oracle
defines the expected results; PostgreSQL has to produce the same.

Lists of this migration usually start with syntax: `NVL` becomes `COALESCE`, `SYSDATE` becomes `now()`, `ROWNUM`
becomes `LIMIT`. The database reports those. This case is about statements that run on both and return something
else: the empty string that is NULL, `DATE` with a time in it, `SUBSTR` from the end, a unique constraint over NULLs,
`SELECT INTO` that finds nothing, and a procedure that commits on its own.

| | Before | After |
|---|---|---|
| Database | Oracle 23 (Free, 23.26) | PostgreSQL 17 |
| Driver | Oracle.ManagedDataAccess.Core | Npgsql |
| Empty string | stored as NULL by the database | sent as NULL by the application, `CHECK (col <> '')` on the columns |
| `DATE` | date and time to the second | `timestamp(0)` |
| `NUMBER` without precision | exact decimal | `numeric` |
| Procedures | PL/SQL, one with `PRAGMA AUTONOMOUS_TRANSACTION` | PL/pgSQL with `INTO STRICT`; the audit entry over a second connection |

## Layout

```
database/oracle/                        schema with the two procedures, and data, as on Oracle
database/postgres/schema.mechanical.sql the first translation of the schema, type for type
database/postgres/schema.sql            the schema after the checks
src/Wholesale/OracleStore.cs            before
src/Wholesale/MechanicalPostgresStore.cs the first attempt: each statement translated to PostgreSQL syntax, nothing more
src/Wholesale/PostgresStore.cs          after; every changed statement says what Oracle did without being asked
src/Wholesale/DataCopy.cs               copies rows and sequence positions, verifies with counts and checksums
tests/Wholesale.Tests/                  18 behaviour checks per engine, 9 tests of the data move and its pitfalls
```

## Run it

You need the .NET 10 SDK and both databases. With Docker:

```bash
docker run -d -e ORACLE_PASSWORD=Local_dev_only_1 -p 15210:1521 gvenzl/oracle-free:23-slim-faststart
```

```bash
docker run -d -e POSTGRES_PASSWORD=local_dev_only -p 54325:5432 postgres:17
```

```bash
dotnet test tests/Wholesale.Tests
```

Other servers: set `WHOLESALE_ORACLE` (a user that may create users; every test creates a schema of its own and
drops it) and `WHOLESALE_PG`.

## What is verified, and what is not

| Check | Where | Result |
|---|---|---|
| 18 behaviour checks on Oracle | CI, Oracle 23.26 Free | 18 / 18 |
| The same 18 on PostgreSQL, data copied from Oracle | CI, PostgreSQL 17 | 18 / 18 |
| The same 18 on the mechanical translation | CI | 4 / 18 |
| Data copy: row counts and checksums per table, sequences, pitfalls | CI | 9 / 9 |
| `add_months` against Oracle's `ADD_MONTHS` | CI | 8,766 date and month pairs, all equal |

Not verified:

- **A real PL/SQL code base.** Two procedures of five lines each stand in for what is usually the largest part of
  the work: packages with state, cursors, `BULK COLLECT`, `CONNECT BY`, triggers, `DBMS_*` packages, database links,
  scheduler jobs. None of that is here.
- **Migration tools.** The first translation was written by hand, statement for statement. ora2pg, AWS SCT and
  others make some of these choices better and some differently, depending on their settings. No tool was run.
- **Oracle versions and editions customers actually have.** The checks ran on Oracle 23 Free only, not on 11g,
  12c or 19c.
- **Volume and downtime.** Twenty-one rows are copied one at a time. A real copy is a bulk load of hours or days,
  with a plan for the changes that arrive meanwhile.
- **Performance.** No plans were compared. Hints, optimizer statistics, partitioning and index-organized tables do
  not appear.
- **Other session and database settings.** Oracle ran with `NLS_SORT = BINARY`, byte length semantics and AL32UTF8,
  PostgreSQL with the image's `en_US.utf8`. One test shows that Oracle itself sorts differently once a session sets
  `NLS_SORT = GERMAN`. With other settings the list of differences changes.
- **Time zones.** `SYSDATE` and `LOCALTIMESTAMP` were not compared across servers in different zones.

## The first attempt

[`MechanicalPostgresStore`](src/Wholesale/MechanicalPostgresStore.cs) is the Oracle code with every statement
translated: `NVL` to `COALESCE`, `DECODE` to `CASE`, `ADD_MONTHS` to `+ interval '1 month'`, `ROWNUM` to `LIMIT`,
`seq.NEXTVAL` to `nextval()`, `BEGIN proc(); END;` to `CALL`. The schema is translated type for type: `NUMBER(10)` to
`integer`, `NUMBER` to `double precision`, `DATE` to `date`. It compiles, the data copies without an error, and
every statement is valid PostgreSQL. Against the checks:

| | Checks passing |
|---|---|
| Oracle | 18 of 18 |
| Mechanical translation | 4 of 18 |
| Finished version | 18 of 18 |

One of the fourteen failures is an error message. The other thirteen are answers.

## What Oracle did without being asked

| Check | Oracle | Translated statement on PostgreSQL |
|---|---|---|
| Display name of a customer without a title | `Anna Berg` | NULL |
| Masked IBAN, `'**** ' \|\| SUBSTR(iban, -4)` | `**** 3000` | `**** DE89370400440532013000` |
| Customers by last name | `Berg, Zimmer, de Vries, von Stein, Österle` | `Berg, de Vries, Österle, von Stein, Zimmer` |
| Time of an order placed at 16:40 | `16:40:00` | `00:00:00` |
| Order saved with an empty note | note is NULL, listed under "no note" | note is `''`, not listed |
| Payment due, a month after 28 February | 31 March | 28 March |
| Status of an order that has not shipped | `open` | `shipped` |
| Packs for 7 pieces in packs of 2, 120 in packs of 50 | 4 and 3 | 3 and 2 |
| Order for exactly the credit limit of 300.00 | accepted | refused |
| Audit entry of a refused order | 1 entry | none |
| Unknown discount code | refused | accepted, the order carries the code and no discount |
| Second product with the same SKU and no variant | refused | accepted |
| Price list import with known products in it | adds 3, skips 1 | `current transaction is aborted` |
| Delivery date of a product without a confirmed restock date | none ("on request") | 15 January 2027 |

**The empty string is NULL.** Oracle stores `''` as NULL and treats `text || NULL` as the text. Two checks depend on
it. The display name concatenates an optional title and comes back as NULL on PostgreSQL. An order form sends `""`
for an empty note; on Oracle the order then counts as "without a note", on PostgreSQL it holds an empty string and
drops out of `WHERE note IS NULL`. The finished version uses `concat_ws`, converts `""` to NULL in one function of
the store, and puts `CHECK (note <> '')` on the columns so that a second writer cannot bring empty strings in.

**`SUBSTR` with a negative position** counts from the end on Oracle. PostgreSQL's `substr` starts before the string
and returns all of it: the masked IBAN shows the whole IBAN. `right(iban, 4)` is the equivalent. The first version of
that fix failed too: for a customer without an IBAN Oracle returns `'**** '` and not NULL, because of the rule above.
The check found it on the first run.

**`DATE` has a time.** Translated to `date`, the copy runs without an error and cuts every time to midnight. The
checksum comparison in [`DataCopy`](src/Wholesale/DataCopy.cs) reports the `orders` table as different; the row
counts are equal. The finished schema uses `timestamp(0)`.

**Integers divide differently.** `quantity / pack_size` is 3.5 on Oracle, where both are `NUMBER`. As `integer`
columns on PostgreSQL the same expression is 3, and `CEIL` has nothing left to round up. The columns stay `integer`;
the statement casts.

**A `NUMBER` without precision is exact.** As `double precision`, 6 × 0.35 + 9 × 33.10 is 300.00000000000006, which
is more than a credit limit of 300.00. The order is refused. The finished schema uses `numeric`.

```sql
-- Oracle                                    -- first translation: the audit entry is rolled back with the order
CREATE PROCEDURE log_refusal (...) AS        CREATE PROCEDURE log_refusal (...) LANGUAGE plpgsql AS $$
    PRAGMA AUTONOMOUS_TRANSACTION;           BEGIN
BEGIN                                            INSERT INTO audit_log ...;
    INSERT INTO audit_log ...;               END;
    COMMIT;                                  $$;
END;
```

**Autonomous transactions do not exist.** The pragma has no counterpart, and the `COMMIT` cannot stay either: a
test shows PostgreSQL refusing it (`2D000`) in a procedure called inside a transaction. With both removed the
procedure still runs, and its row disappears when the caller rolls back. The finished version writes the entry over
a connection of its own.

**`SELECT INTO` that finds no row** raises `NO_DATA_FOUND` in PL/SQL. In PL/pgSQL the variable becomes NULL and the
procedure carries on: the order is updated with a discount code that does not exist and a discount of NULL, and the
caller is told that it worked. `INTO STRICT` restores the error (`P0002`).

**A unique constraint over NULLs.** Oracle treats `('BOLT-M8', NULL)` twice as a duplicate. PostgreSQL treats NULLs
as distinct unless the constraint says `NULLS NOT DISTINCT` (PostgreSQL 15 and later).

**`DECODE` matches NULL with NULL.** `DECODE(shipped_at, NULL, 'open', 'shipped')` translated to
`CASE shipped_at WHEN NULL` never matches: every order is shown as shipped.

**`GREATEST` and `LEAST`** return NULL on Oracle when any argument is NULL. PostgreSQL ignores NULL arguments, and a
product whose restock date nobody confirmed gets a delivery date.

**`ADD_MONTHS` keeps the end of the month.** 28 February 2027 plus one month is 31 March on Oracle and 28 March with
an interval. The finished schema has an `add_months` function; a test compares it with Oracle for every day from 2027
to 2030 and six month offsets. The plain interval differs in 93 of the 8,766 pairs.

**Sort order.** Oracle with `NLS_SORT = BINARY` sorts by bytes: capitals, then lower case, then umlauts. PostgreSQL's
`en_US.utf8` sorts like a dictionary. The finished version asks for `COLLATE "C"` to keep the list as it was. Whether
the byte order is what users want is a fair question, to be decided on purpose and not by the migration.

**A failed statement ends the transaction.** Oracle undoes the failed insert and lets the transaction continue, so
"insert, catch the duplicate, go on" works. On PostgreSQL every statement after the failure is refused.
`INSERT ... ON CONFLICT DO NOTHING` replaces the pattern.

## Two differences in the other direction

`VARCHAR2(40)` is 40 bytes on Oracle unless the column says `CHAR`. A name of 40 characters with umlauts is refused
there (`ORA-12899`) and fits into `varchar(40)` on PostgreSQL. And the list of customers above: Oracle sorts it the
"PostgreSQL way" as soon as a session sets `NLS_SORT = GERMAN`, so the order that users know depends on how the old
application connected. Both are recorded as tests of their own.

## Moving the data

[`DataCopy.VerifyAsync`](src/Wholesale/DataCopy.cs) reads every table from both databases and compares row counts
and a SHA-256 over all values, normalised so that the same value gives the same text from either driver. One test
changes a price by a cent on the PostgreSQL side and expects the verification to notice.

Sequences are not rows and are copied separately, from `USER_SEQUENCES.LAST_NUMBER`. With Oracle's default cache of
20 the last order on Oracle had id 5 and the first on PostgreSQL got 25: a gap, and no collision.
