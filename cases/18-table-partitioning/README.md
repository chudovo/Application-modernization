# Case 18: Partitioning a large table by month

An events table that has been growing for years as one PostgreSQL table, and the same table partitioned by month.
The reason for the change is retention: deleting old rows from the single table is slow, writes a lot of
write-ahead log and gives no disk space back.

Twenty behaviour checks define what the application expects from the table. The old table passes them all. A
first attempt that declares the table as partitioned and fixes what PostgreSQL complains about passes 13. The
finished version passes 20, is measured against the other two with 600 000 rows, and is put in place while eight
clients keep writing.

| | Before | After |
|---|---|---|
| `events` | one table | partitioned by month, with a default partition |
| Unique across the table | `id`, `event_key` | the same two, kept in `event_refs`, a table that is not partitioned |
| Retention | `DELETE` | `DROP TABLE` of whole months, `DELETE` for the rest |
| Disk space back after removing 6 of 24 months | 0 MB | 51 MB, 18 ms after the start |
| Database | PostgreSQL 17 | PostgreSQL 17 |

## Layout

```
database/before.sql           the table before the change
database/first-attempt.sql    the same table declared as partitioned, with the changes PostgreSQL insists on
database/steps/               1-expand, 2a to 2c, 3a-build, 3b-mirror, 4-swap, 5-contract
src/EventLog/                 IEventLog and three implementations: HeapEventLog (before), FirstAttemptEventLog,
                              PartitionedEventLog (after)
src/EventLog/Partitions.cs    creating and dropping monthly partitions
src/EventLog/Migration.cs     Migrator (lock timeout and retry) and Backfill (batches, comparison of the tables)
tests/EventLog.Tests/         behaviour checks, compatibility matrix, rollout under load, pitfalls, measurements
```

## Run it

You need the .NET 10 SDK and a PostgreSQL server. With Docker:

```bash
docker run -d -e POSTGRES_PASSWORD=local_dev_only -p 54320:5432 postgres:17
dotnet test tests/EventLog.Tests
```

Another server: set `EVENTLOG_PG`. The tests create and drop their own databases. The measurements create the
`pg_walinspect` extension, so the user has to be a superuser.

## The table and its contract

An event has an id, a key chosen by the sender, a time, an account and an amount. Notes can be attached to it.
The application appends events, reads one by id, lists an account's events in a period, sums by month, corrects a
wrong time, and removes everything older than a cutoff.

Three of the rules matter for what follows. A sender that gets no answer sends the event again with the same key,
and the retry must not be stored twice, whatever time it carries. Events arrive with any time: years late, or from
a clock that runs ahead. And a note cannot exist without its event.

## The first attempt

`PRIMARY KEY (id)` and `UNIQUE (event_key)` are refused on a table partitioned by `occurred_at`: *unique
constraint on partitioned table must include all partitioning columns*. The foreign key from notes is refused for
the same reason. The first attempt does what the error messages suggest: it adds `occurred_at` to both keys and
drops the foreign key. Every statement is valid. Seven of the twenty checks fail, and four of the seven are not
errors:

| Check | Old table | First attempt |
|---|---|---|
| A retry stamped one second later | same event | stored twice |
| A retry sent at 23:59 on the last day of a month and again after midnight | same event | stored twice |
| A retry of an event whose time was corrected | same event | stored twice |
| A note for an event that does not exist | refused | accepted |
| An event that arrives years late | stored | `no partition of relation "events" found for row` |
| An event from a clock that runs a year ahead | stored | the same error |
| Retention removes an old event that arrived late | removed | the same error, when the event arrives |

`UNIQUE (event_key, occurred_at)` means unique per timestamp. Two more things do not show in the checks: after
retention, the notes of 20 removed events were still there, and a lookup by id searches all 25 partitions.

## The finished version

**What has to be unique across the table lives outside it.** `event_refs (id, event_key, occurred_at)` is an
ordinary table with a primary key on `id` and a unique key on `event_key`. Storing an event claims the key there
and stores the row only if the claim succeeded, in one statement:

```sql
WITH claimed AS (
    INSERT INTO event_refs (id, event_key, occurred_at) VALUES (nextval('event_ids'), $1, $2)
    ON CONFLICT (event_key) DO NOTHING
    RETURNING id
)
INSERT INTO events (id, event_key, occurred_at, account_id, kind, amount_cents)
SELECT id, $1, $2, $3, $4, $5 FROM claimed
RETURNING id
```

Notes reference `event_refs (id)`, so the foreign key and its cascade are back. A lookup by id asks `event_refs`
for the time first, and PostgreSQL then opens one partition:

```sql
SELECT ... FROM events WHERE id = $1 AND occurred_at = (SELECT occurred_at FROM event_refs WHERE id = $1)
```

**A default partition takes what has no month yet.** Late events and events from the future are stored there.

**Retention** drops the partitions that lie wholly before the cutoff, deletes the rest from the month the cutoff
falls into and from the default partition, and deletes the entries in `event_refs`, whose notes follow by cascade.

## Measured

600 000 events, 25 000 a month for 24 months, in all three versions. Run in CI on PostgreSQL 17. Pages, bytes and
megabytes are counted by PostgreSQL; times are from that one run.

| | Before | First attempt | After |
|---|---|---|---|
| Passes the contract | 20 / 20 | 13 / 20 | 20 / 20 |
| Size on disk with indexes | 233.8 MB | 232.8 MB | 286.7 MB |
| Report over one month | 2 525 pages, 5.8 ms | 890 pages, 5.3 ms | 890 pages, 5.4 ms |
| One account, one month | 55 pages | 53 pages | 53 pages |
| One account, all time | 1 210 pages | 1 248 pages | 1 248 pages |
| One event by id | 4 pages | 49 pages, 25 partitions | 7 pages, 1 partition |
| Storing an event, WAL records | 449 bytes | 439 bytes | 646 bytes |
| Retention of 150 000 events, time | 659 ms | 30 ms | 640 ms, the space is free after 18 ms |
| Retention, WAL with page images | 47.6 MB | 0.4 MB | 16.8 MB |
| Disk space given back | 0 MB, also after `VACUUM` | 58.1 MB | 51.0 MB |

Three things to read from this.

Queries did not get faster. The old table has an index on the time, and a month of an append-only table is one
stretch of it. Partitioning is not a substitute for an index.

The first attempt is the cheap one, and it is the one that stores a payment twice.

Keeping the old guarantees costs 53 MB (23 percent) for `event_refs`, 44 percent more WAL per stored event, and a
retention run that takes as long as before, because 150 000 entries in `event_refs` are still deleted one by one.
What is left of the gain: the disk space comes back, at once, and the run writes about a third of the WAL. If
retries could only arrive within a few days, a unique key per partition would do and `event_refs` would not be
needed. That is a question for the senders, not for the database.

## Getting there on a live table

| | Database | Application |
|---|---|---|
| 1 | **Expand**: `event_refs`, kept up to date by a trigger; existing events copied in batches | old release |
| 2 | Notes reference `event_refs` (2a add `NOT VALID`, 2b validate, 2c drop the old key) | old release |
| | | deploy the new release, which also works on the old table |
| 3 | **Build**: partitioned table, its monthly partitions, then a mirror trigger; rows copied in batches | new release |
| | Gate: the two tables compared row by row, 0 differences | |
| 4 | **Swap**: rename both tables in one transaction | new release |
| 5 | **Contract**: drop the old table | new release |

Release by state, number of the 20 checks that pass
([`CompatibilityTests.cs`](tests/EventLog.Tests/CompatibilityTests.cs)):

| | Before | 1 Expanded | 3 Building | 4 Swapped | 5 Contracted |
|---|---|---|---|---|---|
| Old release | 20 | 20 | 20 | 5 | 5 |
| New release | 3 | 20 | 20 | 20 | 20 |

The load test runs the whole sequence, then adds three partitions, while eight clients store events, retry them,
correct times, and compare what they read with their own books. In CI: 17 547 operations, 0 failures, 8 867 events,
every schema step through on the first attempt.

It did not start that way. Three findings from the runs before it was green:

- **Step 2 as one transaction never got through.** It locked `event_refs` first and `events` last; every insert of
  the application locks them in the other order. All 50 attempts ended in the lock timeout. Hence three files.
- **Moving rows out of the default partition with the lighter lock loses reads.** `ATTACH PARTITION` locks the
  parent only against schema changes. In three local runs of 12 890 to 15 138 operations, 9, 15 and 16 failed:
  inserts with `new row for relation "events_default" violates partition constraint`, and lists that returned
  fewer events than exist. A test reproduces both: an insert during the attach fails, and a list started during
  the attach returns 0 of 5 events, then 5 of 5 when asked again. `Partitions.EnsureMonthsAsync` therefore locks
  the whole table for the few statements, with a lock timeout.
- **A `FOR UPDATE` on a row the same statement updates returns nothing.** The first version of the time correction
  was one statement with three parts; it updated `event_refs` and silently left the event where it was. The
  contract caught it.

## What is verified, and what is not

| Check | Where | Result |
|---|---|---|
| 20 behaviour checks, old table | CI, PostgreSQL 17 | 20 / 20 |
| The same 20, finished version | CI | 20 / 20 |
| The same 20, first attempt | CI | 13 / 20, exactly the seven above |
| 2 releases in 5 schema states | CI | 10 / 10 as in the matrix |
| The whole migration and a maintenance run under load from 8 clients | CI | 0 failed operations, books agree |
| Pitfalls: refused constraints, duplicates, orphaned notes, default partition, both locks, lock queue, detach, two releases storing the same 300 events, the gate, a restarted copy | CI | 12 / 12 |
| Measurements, three versions | CI | table above |

Not verified:

- **A large table.** 600 000 rows fit in memory. With hundreds of millions, the copy takes hours, `VACUUM` and
  replication lag matter, and the times above say nothing. The page and byte counts scale; the milliseconds do not.
- **A scheduler.** `EnsureMonthsAsync` and retention are called by the tests. In production something has to call
  them every month, and something has to notice when it did not. The default partition turns a missed run into a
  repair job instead of an outage, no more.
- **Rollback after the swap.** The old table is kept until step 5, but nothing copies changes back into it.
- **A real deployment.** "Deploying a release" means swapping which class handles requests.
- **Other databases, other partition keys.** Everything about locks and constraints here is PostgreSQL 17 with
  range partitions on a timestamp.

## Related

- [Case 07](../07-zero-downtime-schema-change/): changing a column with expand and contract; the same migrator.
- [Case 11](../11-sql-server-to-postgresql/): moving to PostgreSQL in the first place.
- Write-up: [EN](https://legacymodernizationhub.com/cases/postgresql-table-partitioning-example/),
  [DE](https://legacy-modernisierung.de/fallbeispiele/postgresql-tabelle-partitionieren-beispiel/)
