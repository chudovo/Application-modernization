# Case 21: Splitting a shared database

Two applications and one PostgreSQL database. The customer application owns the table `customers`, the order
application owns `orders`, and each of them uses the table of the other one wherever that was the shortest way:
a join for the name, a foreign key, a row lock, one more `UPDATE` in the same transaction. This is how most
systems are integrated before anybody calls them services, and it is the reason why "one database per service"
is the step of a microservice migration that gets postponed longest.

This case splits that database. Three versions, and one HTTP contract of 20 scenarios that does not know which of
them answers or how many databases there are:

| | Shared database | First split | Two databases |
|---|---|---|---|
| Databases | 1 | 2, on two servers | 2, on two servers |
| The order service learns about customers | by joining the table | by calling the customer service for every row | from a feed of changes, into a copy of three columns |
| Foreign key from orders | to `customers` | none | to the copy |
| Blocking a customer puts open orders on hold | second `UPDATE`, same transaction | HTTP call after the commit | the order service does it when it reads the change |
| Contract, 20 scenarios | 20 | 14 | 20 |
| Calls to the other service to list 20 orders | 0 | 20 | 0 |
| Order list while the customer service is down | works | 500 | works |

The second half of the case is the move itself: seven SQL scripts that take a running system from the first
column to the third, with logical replication for the last step, executed in CI while six clients keep sending
requests.

## Layout

```
database/before.sql              the shared database
database/first-split-*.sql       the first split: the same two tables in two databases
database/roles.sql               a login per service
database/customers.sql           the finished customer database: customers, the feed, the trigger that fills it
database/orders.sql              the finished order database: orders, the copy of customers, the feed position
database/migration/01..07        the move, step by step
before/Customers.Before/         the old customer application
before/Orders.Before/            the old order application
attempt/                         the first split: Customers.Attempt, Orders.Attempt
after/Customers/                 the customer service
after/Orders/                    the order service and its reader of the feed
tests/Split.Tests/               the contract, the feed, the move under load, measurements
```

## What the shared database did without being asked

The contract is written against the old applications first. Seven of its scenarios describe things that are in
no specification, because the database did them:

| Scenario | In the shared database this was |
|---|---|
| 05 A customer with orders cannot be deleted | the foreign key of `orders` |
| 07 An order for an unknown customer is refused | the same foreign key |
| 12 Twenty orders at once against one credit limit: three fit, three are accepted | `SELECT ... FROM customers WHERE id = $1 FOR UPDATE`: the customer row is the lock |
| 14, 15 The order list searches and sorts by customer name, across pages | a join, `WHERE c.name ILIKE`, `ORDER BY c.name`, `LIMIT` |
| 17 Blocking a customer puts the open orders on hold | a second `UPDATE` in the transaction of the customer application |
| 19 While the customer application is down, orders are listed and placed | two processes that only meet in the database |

## The first split

Each service gets its own database. Every statement that crossed the boundary becomes an HTTP call: the join
becomes "fetch the customer for every row", the foreign key becomes "ask the other service first", the second
`UPDATE` becomes a call after the commit. This is the version that comes out when the split is treated as a
change of connection strings.

14 of 20 scenarios pass. The six that fail, with what CI recorded:

| Scenario | First split |
|---|---|
| 12 Credit limit under concurrency | In 20 of 20 rounds more than three orders were accepted, in the worst round all twenty: 6,000 against a limit of 1,000. The lock was a row in a table that is no longer there. |
| 14 Search by customer name | The total says 60 instead of 25, and pages 1 to 6 have 4, 4, 4, 5, 4, 4 rows instead of 10, 10, 5: the filter runs after the page is cut. |
| 15 Sort by customer name | Sorted within each page, not across pages. |
| 16 Search after a rename | The same wrong total. |
| 19 Customer service down | The order list answers 500, placing an order answers 500. |
| 20 Order service down | Blocking a customer answers 500. The customer is blocked anyway, and the order is still open two seconds after the order service is back. Nothing will ever put it on hold. |

Listing 20 orders takes 22 SQL commands and 20 HTTP calls instead of 2 and 0.

## Two databases

**The order service keeps a copy of what it needs.** `order_customers` has three columns of the customer: name,
status, credit limit. The join, the search, the sort, the report and the foreign key use the copy. The row lock
for the credit limit is on the copy as well. The queries are the old ones with another table name.

**The copy is fed from a feed of changes.** A trigger on `customers` writes the state of the customer after every
change into `customer_changes`, in the same transaction. The customer service serves the table as
`GET /changes?after=n`. The order service reads it ten times a second and applies each change to the copy,
together with the new position, in one transaction of its own database. There is no message broker in this case;
[case 10](../10-transactional-outbox/) shows the variant with one.

**Blocking is a change of the customer and nothing else.** The customer service no longer knows that orders
exist. The order service decides what a blocked customer means when it reads the change: open orders go on hold.

**The trigger takes a lock.** A reader that asks for "id > n" loses a change if change 6 is committed before
change 5: it reads 6, moves on, and 5 appears behind it. `pg_advisory_xact_lock` in the trigger makes the ids
follow the order of the commits. Test F1 removes the lock and shows the loss: the customer service says
"Slow AG", the order service still says "Slow GmbH" 1.5 s after the commit, and there is no error anywhere. The
price is one writer of the customers table at a time (test F2).

**Deleting a customer asks the order service.** `POST /internal/customers/{id}/retire` answers 409 if the
customer has orders. Otherwise it marks the copy as deleted, under the same lock an order takes, so that no order
can slip in between the answer and the `DELETE`. If the order service cannot be reached, the customer is not
deleted (503).

**What changed for the users, and has to be agreed with them:**

- A change of a customer reaches the orders later, not in the same instant. In CI, 40 renames were visible in the
  orders after a median of 67 ms and at most 163 ms. In the contract, the scenarios 09, 16, 17 and 20 wait for
  the effect instead of expecting it at once; against the shared database the wait is zero.
- An order placed in the gap after a block is accepted. With the reader slowed down to once a second, such an
  order was accepted and put on hold 741 ms later (test M8).
- Deleting a customer needs the order service. Everything else in either service works while the other is down.

## The move

| Step | Where | What happens | Who runs meanwhile |
|---|---|---|---|
| `01-expand.sql` | shared database | feed table, trigger, a snapshot of all customers as the start of the feed, the copy filled from the same snapshot, a login per service | both old applications |
| release | | customer service, transitional: serves the feed, still puts orders on hold itself | old order application |
| release | | order service: reads the feed, uses the copy | customer service (transitional) |
| release | | customer service, final | order service |
| `02-contract.sql` | shared database | the foreign key moves from `customers` to the copy, the customer login loses its rights on `orders` | both services |
| `03-publish.sql` | shared database | publication for the tables of the order service | both services |
| `04-subscribe.sql` | new server | subscription: copies the tables, then follows every change | both services, still on the old database |
| `05-seal.sql` | shared database | waits for running writes, takes the write rights from the order login, sets a marker | order service gets errors from here |
| `06-switch.sql` | new server | when the marker has arrived: sets the sequence, drops the subscription | order service restarted with the new connection string |
| `07-drop.sql` | shared database | drops the publication and the old tables | both services, two servers |

After `02-contract.sql` the two services share a server and nothing else: the test checks that neither login can
read a table of the other service (PostgreSQL error 42501). The physical move is a separate step with a way back
until `07-drop.sql`.

Three things in these scripts are there because the move fails without them, and each has a test:

- **Sequences are not replicated** (V2). Before `06-switch.sql` the first `INSERT` on the new server fails with
  `duplicate key value violates unique constraint "orders_pkey"`.
- **The `REVOKE` in the seal** (V3, V4). An instance that was forgotten and still points at the old database
  answers 500 for every write after the seal. Without the `REVOKE` it answered 201, and the order was in the old
  database (6 orders there, 5 on the new server).
- **The transitional release.** The old order application does not read the feed. If the customer service stopped
  writing to `orders` one release earlier, a block would not reach the open orders in between.

## Run it

You need the .NET 10 SDK and Docker. The move needs two servers that can reach each other and `wal_level = logical`:

```bash
docker network create split
docker run -d --name pg-shared --network split -e POSTGRES_PASSWORD=local_dev_only -p 54321:5432 postgres:17 -c wal_level=logical
docker run -d --name pg-orders --network split -e POSTGRES_PASSWORD=local_dev_only -p 54322:5432 postgres:17 -c wal_level=logical
```

```bash
dotnet test tests/Split.Tests --filter "Category!=FirstSplit"     # everything that has to pass
tests/expect-first-split.sh                                       # the contract against the first split: 6 of 20 fail
```

Other servers: set `SPLIT_PG_SHARED`, `SPLIT_PG_ORDERS` and `SPLIT_PG_SHARED_INTERNAL` (how the second server
reaches the first). The tests create and drop their own databases. They also create two roles on each server
(`customers_svc`, `orders_svc`) and leave them there.

## What is verified, and what is not

All numbers are from the CI run of 9 December 2026 (PostgreSQL 17.12, two servers in Docker on one GitHub runner).

| Check | Result |
|---|---|
| Contract of 20 scenarios, two old applications on one database | 20 / 20 |
| Contract of 20 scenarios, two services on two servers | 20 / 20 |
| Contract of 20 scenarios, first split (a job of its own) | 14 / 20 |
| The feed: a late commit without and with the lock, rebuilding the copy from change 0 | 3 / 3 |
| The move under load, and three tests for its traps | 4 / 4 |
| Measurements and what the first split leaves behind | 10 / 10 |

The move under load: six clients sent 12,363 requests in 17 s while the seven scripts, three releases and the restart on the new server were
applied. 5,320 orders were accepted and 5,320 are in the new database. The copy of 966 customers is identical to
the customers table after 2,594 changes in the feed. No blocked customer has an open order, no customer is over
the credit limit, and both databases have exactly the schema a fresh installation would have. 55 requests failed
while a service was being replaced, 46 of them at the switch to the new server. From the seal until the order
service was running on the new server took 106 ms, and the longest time without an accepted order around the
switch was 191 ms.

| SQL commands / calls to the other service | Shared database | First split | Two databases |
|---|---|---|---|
| Place an order | 4 / 0 | 3 / 1 | 4 / 0 |
| Read an order | 1 / 0 | 2 / 1 | 1 / 0 |
| List 20 orders | 2 / 0 | 22 / 20 | 2 / 0 |
| Search by customer name | 2 / 0 | 22 / 20 | 2 / 0 |
| Report, top 5 customers | 1 / 0 | 6 / 5 | 1 / 0 |
| Block a customer | 2 / 0 | 2 / 1 | 1 / 0 |

Scenario 12 against the first split is a race between requests. It failed in CI and in eight local runs in a row; the check script accepts a run in which it passes by chance.

Not verified:

- **A real deployment.** The services are replaced by stopping one process and starting another on the same
  port, which is why requests fail in between. Behind a load balancer with two instances the releases would
  overlap instead. The 106 ms are the time of the scripts and one restart on one machine, not a promise for a
  production database.
- **Size.** The tables that moved had a few thousand rows. The first copy of a large table takes hours, and the
  replication slot holds back WAL on the old server for as long as it takes.
- **Two tables, one direction.** A real shared database has dozens of tables and reads in both directions. Here
  only the order service needs data of the other one. Finding the boundaries is not part of this case;
  [case 17](../17-modular-monolith/) draws them inside one database first.
- **A managed database.** Logical replication on Amazon RDS, Azure Database for PostgreSQL or Cloud SQL needs
  its own settings and rights. Nothing here ran on one of them.
- **The way back after the switch.** Until `07-drop.sql` the old tables are complete up to the seal. Orders
  accepted on the new server afterwards are not replicated back; returning would need a second subscription in
  the other direction, and that was not built.
- **Deleting customers under load.** The load creates, renames, blocks and unblocks customers. Deleting is
  covered by the contract, not by the load.
- **Changes that are not in the feed.** The order service knows three columns. A fourth one means a new column
  in the feed, in the copy, and a backfill.
- **Reports across both databases.** The report in this case needs orders and customer names, and the copy has
  the names. A report that needs columns the copy does not have needs its own answer.

## Write-up

- English: https://legacymodernizationhub.com/cases/splitting-a-shared-database/
- German: https://legacy-modernisierung.de/fallbeispiele/gemeinsame-datenbank-aufteilen/
