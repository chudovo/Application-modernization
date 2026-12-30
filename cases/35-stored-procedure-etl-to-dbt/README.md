# Case 35: The nightly load of a warehouse moves from stored procedures to dbt

Three PL/pgSQL procedures have filled a small data warehouse every night for years: the lines of the till
receipts of four stores, and the daily revenue per region that controlling reads. Moving them to dbt looks like
a matter of copying: each procedure becomes a model, the cursor becomes a `select`, the lookups become joins,
and new days are appended the way the documentation shows.

The procedures are 62 lines. What they do is only partly in the SQL a model can take over. A loop decided line
by line. `SELECT ... INTO` took one row, however many there were. Three days were deleted and loaded again
every night. One call was one transaction. And the tables themselves were never touched: their grants, their
constraints and a view somebody made by hand had been there since the first day.

Sixteen checks describe what the old job does and run against all versions. The dbt project a tutorial leads
to passes five of them. Over a generated month it ends 9 of 30 nights with an error, loses 2,072 of 17,953
lines, and on the first morning controlling can no longer read its table.

| | Before | After |
|---|---|---|
| Job | `CALL etl.nightly()` from the scheduler of the database server | `dbt build`, dbt Core 1.12 with dbt-postgres 1.11 |
| Late, corrected and cancelled lines | three days deleted and loaded again, in the procedure | the same, as a `pre_hook` of an append-only incremental model |
| A line that cannot be read | caught by an exception handler in the loop, written to `rejects` | `pg_input_is_valid()` in the staging model, the same row in `rejects` with the same reason |
| A lookup that finds nothing or too much | `SELECT ... INTO`: no row means a default, two rows mean the first | a left join with the default written down, a lateral join that names which row |
| One night | one transaction | one transaction per model, tests on the staging model before anything is written |
| Tables, grants, the view of controlling | created once, never touched | the same tables, `full_refresh: false`, the grant in the model |
| Contract checks passed | 16 of 16 | 16 of 16, after 5 of 16 in the first port |

## What the job does

Every night an import leaves the export of the tills in `src.sales_lines`: text columns, amounts with a decimal
comma, and only the lines of the last three days. `etl.load_sales` deletes these three days from
`dwh.fact_sales` and loads them again, line by line: it reads the amount, looks up the region of the store and
the group and VAT rate of the article, computes net and VAT, and writes lines it cannot read to `dwh.rejects`.
`etl.build_daily` does the same for `dwh.agg_daily_revenue`, one row per day and region. Controlling reads
that table as the role `reporting`, directly and through the view `reporting.month_revenue`.

Days older than three days exist nowhere but in the warehouse.

## Layout

```
db/schema.sql             the warehouse as it stands on the server: tables, constraints, grants, the view
db/setup.sh               two roles and a database on a local PostgreSQL 16
before/procedures.sql     etl.load_sales, etl.build_daily, etl.nightly
before/nightly.sh         what the scheduler starts
first-port/               each procedure as a dbt model, the way a tutorial does it
after/                    the finished dbt project: one staging model, three incremental models, five tests
contract/                 16 checks for every version, 3 differences on purpose, 5 checks for the dbt versions
harness/warehouse.py      delivers an export, runs a night, reads the tables
scripts/month.py          a generated month under the procedures and under a dbt version, table against table
```

## The contract

A check delivers an export into the staging table, runs the job of the version, and reads what people find in
the morning: the lines, the daily revenue, the rejects, and what the role `reporting` may still read. Every
check starts from a warehouse that already holds a day of October loaded by the procedure, because that is the
situation of a migration: the tables exist and have a history.

| | Procedures | First port | Finished version |
|---|---|---|---|
| Contract (`c01`–`c16`) | 16 / 16 | 5 / 16 | 16 / 16 |
| Differences on purpose (`d01`–`d03`) | 3 / 3 | not run | 0 / 3, as intended |
| Full refresh and a failing model (`p01`–`p03`) | not run | 1 / 3 | 3 / 3 |
| The night of the change (`h01`, `h02`) | not run | 1 / 2 | 2 / 2 |

The build is green only if the first port fails exactly `c04 c05 c06 c07 c08 c09 c10 c11 c12 c14 c15 p01 p02 h02`
and the finished version exactly `d01 d02 d03`.

## The first port: 5 of 16

`first-port/models/fact_sales.sql` is `etl.load_sales` with the loop removed:

```sql
{{ config(materialized='incremental') }}

with lines as (
    select
        s.line_id,
        s.sold_on::date as sold_on,
        ...
        replace(s.gross, ',', '.')::numeric as gross,
        a.vat_rate
    from {{ source('src', 'sales_lines') }} s
    join {{ source('src', 'store_region') }} r on r.store = s.store
    join {{ source('src', 'articles') }} a on a.article = s.article
)

select ... from lines
{% if is_incremental() %}
where sold_on > (select max(sold_on) from {{ this }})
{% endif %}
```

`agg_daily_revenue` is the `select` of `etl.build_daily` with `materialized='table'`. Quiet nights pass. The
eleven checks that fail:

| What happens | Procedures | First port |
|---|---|---|
| A store delivers a day two days late (`c04`) | the lines are loaded under their day | never loaded: the table already holds a later day |
| A store corrects a line (`c05`) | the new amount | the old amount stays |
| A store cancels a line (`c06`) | the line is gone | the line stays |
| One amount reads `12,5O` (`c07`, `c08`) | the line is in `rejects`, the others are loaded | the model fails, nothing of the night is loaded |
| An article nobody has entered yet (`c09`) | booked as `SONSTIGE` at 19 % | the lines are missing, the night is green |
| A store has two rows in the list of stores (`c10`) | its lines are counted once | its lines come out of the join twice, the primary key refuses, the night fails |
| A store is not in the list (`c11`, `c12`) | the night fails, nothing changes | the lines of the store are missing, the night is green |
| The morning after (`c14`) | controlling reads the daily revenue | `permission denied for table agg_daily_revenue` |
| The view of controlling (`c15`) | answers | `relation "reporting.month_revenue" does not exist` |

The last two rows have nothing to do with the data. The `table` materialization builds a new table, renames it
into place and drops the old one with `cascade`. The grant belonged to the old table, and so did the view.

### A month

`scripts/month.py` generates thirty nights of four stores, 150 lines per store and day. 360 lines arrive a day
or two late, 83 are corrected and 52 cancelled the day after, three amounts cannot be read, and one article is
sold 25 times before somebody enters it. The month runs under the procedures and under a dbt version, and the
tables are compared.

| | Procedures | First port | Finished version |
|---|---|---|---|
| Nights that end with an error | 0 | 9 | 0 |
| Lines in `fact_sales` | 17,953 | 15,921 | 17,953 |
| Lines missing | | 2,072 | 0 |
| Lines that should be gone | | 40 | 0 |
| Lines with other values | | 57 | 0 |
| Days whose daily revenue differs | | 26 of 30 | 0 |
| Days without any daily revenue | | 3 | 0 |
| Gross revenue | 913,859.46 EUR | 808,954.69 EUR | 913,859.46 EUR |
| Rows in `rejects` | 9 | 0 | 9, the same rows |
| Controlling can read the daily revenue | yes | no | yes |

An unreadable line stays in the export for three nights, so each of the three costs the first port three
nights. When it is gone, the model takes up again behind the last day it has seen: the day of the unreadable
line was never loaded and never will be.

### A full refresh

`dbt run --full-refresh` is what the documentation recommends when the logic of an incremental model changes.
At the end of the month the fact table of the first port holds 15,922 lines of 28 days. After the same night
with `--full-refresh` it holds 1,780 lines of 3 days: what the export had. The finished version holds 17,954
lines of 31 days before and after (`p01`).

## The finished version

One staging model takes every decision the loop took, as columns. `pg_input_is_valid` and
`pg_input_error_info` (PostgreSQL 16) accept exactly what a cast accepts and give the message the exception
handler wrote, so `rejects` holds the same rows as before:

```sql
case
    when sold_on is null then (pg_input_error_info(sold_on_text, 'date')).message
    when not pg_input_is_valid(gross_text, 'numeric(12,2)') then (pg_input_error_info(gross_text, 'numeric(12,2)')).message
    when not pg_input_is_valid(qty_text, 'integer') then (pg_input_error_info(qty_text, 'integer')).message
end as reject_reason
```

The two lookups say what they do when they find nothing, or more than one row:

```sql
left join {{ source('src', 'articles') }} a on a.article = l.article
left join lateral (
    select region
    from {{ source('src', 'store_region') }} r
    where r.store = l.store and r.valid_from <= l.sold_on
    order by r.valid_from desc
    limit 1
) r on true
```

The fact table is the table the procedure filled. The model appends to it, after a hook has deleted the three
days of the run in the same transaction (`p03`):

```sql
{{ config(
    pre_hook="delete from {{ this }} where {{ in_window('sold_on') }}"
) }}
```

```yaml
marts:
  +materialized: incremental
  +incremental_strategy: append
  +full_refresh: false
  +on_schema_change: fail
```

- **The tables are never rebuilt.** dbt appends to a table it finds under the name of an incremental model,
  whoever created it. After the first night under dbt the three tables have the object ids they had under the
  procedure (`h02`), and with them the primary keys, the grant and the view.
- **`on_schema_change: fail` found the first mistake.** A `case` expression loses the `(12,2)` of a numeric
  column. dbt refused the first run because `gross` had become `numeric`. The procedure had rounded in a
  declaration, `v_net numeric(12,2)`; the model has to round in a cast.
- **Tests before anything is written.** `not_null` on the region and `unique` on the line id run on the
  staging view. A store without a region stops the night before a single row has changed, as the `NOT NULL`
  of the daily revenue did under the procedure.
- **Somebody is told.** Lines of an unknown article are booked as before, and a test with `severity: warn`
  names the article.
- **The grant is in the model**, and the view of controlling is an exposure in the project.

## Three differences on purpose

- **A store listed twice (`d01`).** The procedure booked the store under the row the database returned first.
  In every run here that was the older row, `West`, although the store had moved to `Sued` on 1 October. The
  finished version takes the row that was valid on the day of the sale.
- **A night that is cut off (`d02`).** The check ends the database session of the job at the moment it wants
  to write the daily revenue. Under the procedure nothing has changed. Under dbt the lines of the day are in
  the fact table and the daily revenue is yesterday's, until the next start (`c16`: the next start puts both
  right). A singular test compares the two tables at the end of every run.
- **A line number that comes twice (`d03`).** The procedure loaded the first and wrote the second to
  `rejects`. The finished version stops the night before anything is written.

## What is verified, and what is not

Numbers are from GitHub Actions run 52726213208: ubuntu-24.04, PostgreSQL 16.16, Python 3.12.16, dbt Core
1.12.8, dbt-postgres 1.11.0.

Not verified:

- **Size.** The largest table here has 18,000 rows. A night took under a tenth of a second under the procedures and 3.6 s under
  dbt, nearly all of it dbt starting. Nothing here says how a set-based model compares with a cursor on a
  hundred million rows, where it is usually the reason for the migration.
- **Another database.** Everything runs on PostgreSQL 16. `pg_input_is_valid`, hooks inside the transaction of
  a model and `drop ... cascade` in the `table` materialization are properties of PostgreSQL and its adapter.
  T-SQL and PL/SQL procedures have habits of their own; a T-SQL variable, for one, keeps its old value when a
  `SELECT` finds no row.
- **History that changes.** No slowly changing dimension, no dbt snapshot. Regions are booked into the line.
- **Empty fields.** A line without an amount or without a store was not part of any check.
- **A scheduler.** The checks start `night.sh` themselves. Nothing was scheduled, retried or alerted on.
- **Two runs at once**, and a reader in the middle of a run.
- **dbt 2.** The project was written for dbt Core 1.12.

## Run it

```
sudo apt-get install postgresql-16     # or any local PostgreSQL 16
db/setup.sh                            # roles etl and reporting, database warehouse
./run.sh before                        # 16 + 3 checks, seconds
./run.sh first-port                    # fails 11 of 16 and 3 of 5
./run.sh after                         # fails the 3 differences, on purpose
./run.sh month first-port              # the month above
```

## Pages

- EN: https://legacymodernizationhub.com/cases/stored-procedure-etl-to-dbt-migration/
- DE: https://legacy-modernisierung.de/fallbeispiele/stored-procedures-zu-dbt-migration/
