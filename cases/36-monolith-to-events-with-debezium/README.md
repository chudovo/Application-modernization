# Case 36: A monolith starts publishing events, with change data capture and Debezium

A shop application saves an order and, in the same transaction, creates the shipment, books the turnover of
the customer and queues the confirmation mail. Shipping, loyalty and mail are to become services of their own.
Change data capture promises the cheapest way there: the application stays as it is, Debezium reads the
write-ahead log of its database, every change of a row becomes a message in Kafka, and the three parts
subscribe.

The application never sent rows to anybody. It called three functions at the moments that mattered and said
what had happened. A row says what an order looks like now. It does not say what happened to it, it carries
every column whether or not anybody outside may see it, and it changes for reasons that interest nobody.

Thirteen checks describe what the three parts see today and run against all versions. The pipeline a tutorial
leads to passes eight of them. On a generated first day it queued 2,124 mails where the old application queued
1,517, booked 288,082.28 EUR of turnover instead of 223,850.83 EUR, and published the IBAN of every order.

| | Before | After |
|---|---|---|
| Shipping, loyalty and mail learn about an order | from a function call in the transaction of the order | from an event in Kafka, about half a second later |
| What tells them | the application: placed, cancelled, new address | the application: the same three events, written to an outbox table in the transaction of the order |
| What carries it | the call stack | Debezium 3.8 on the outbox table, Kafka 4.4 |
| A remark, the archive job | no call | no event |
| Delivered twice | cannot happen | happens when Kafka Connect is killed; each consumer stores the event id with its work |
| An order shipping does not take | refused at the desk, there is no order | accepted, parked by shipping, the next order is not held up |
| Contract checks passed | 13 of 13 | 13 of 13, after 8 of 13 in the first port |

## Layout

```
db/schema.sql               the database as it stands: orders and their lines, and the tables of the three parts
db/split.sql                what both pipeline versions need: the parts own their tables, one foreign key is dropped
db/after.sql                the outbox, a publication for it, a role that reads nothing else, the slot
before/shop.py              the application: one transaction per order, three calls inside
first-port/                 the application without the three calls, Debezium on orders and order_lines, consumers of rows
after/                      the application with an outbox, Debezium on the outbox, consumers of events
common/services.py          what shipping, loyalty and mail do; called by the application before, by consumers after
pipeline/                   one Kafka broker and one Kafka Connect worker with the Debezium plugin, as local processes
contract/                   13 checks for every version, 3 differences, 4 checks of the pipeline, 2 of the day of the change
scripts/day.py              a generated first day under the old application and under a pipeline version, table against table
```

## The application

```python
with self.conn.transaction(), self.conn.cursor() as cur:
    cur.execute("insert into shop.orders (...) values (...) returning id", ...)
    ...
    services.create_shipment(cur, order_id, address, instructions, deliver_on, lines)
    services.book(cur, customer_id, order_id, int(total * 100))
    services.queue_mail(cur, order_id, "confirmation", email)
```

`cancel_order` and `change_address` look the same. `add_remark` and the nightly `archive` job update the
order and call nobody.

## The contract

A check calls the shop, waits until all three parts have handled everything written so far, and reads their
tables: `shipping.shipments`, `loyalty.accounts`, `mail.queue`. Under the old application nothing has to be
waited for.

| | Old application | First port | Finished version |
|---|---|---|---|
| Contract (`c01`–`c13`) | 13 / 13 | 8 / 13 | 13 / 13 |
| Differences (`d01`–`d03`) | 3 / 3 | 1 / 3 | 0 / 3, as intended |
| The pipeline (`p01`–`p04`) | not run | 0 / 4 | 4 / 4 |
| The day of the change (`h01`, `h02`) | not run | 1 / 2 | 2 / 2 |

The build is green only if the first port fails exactly `c03 c06 c07 c08 c13 d01 d03 h01 p01 p02 p03 p04` and
the finished version exactly `d01 d02 d03`.

## The first port: 8 of 13

`first-port/shop.py` is the application with the three calls taken out.
`first-port/connector.json` is the connector of the Debezium tutorial pointed at two tables:

```json
{
  "connector.class": "io.debezium.connector.postgresql.PostgresConnector",
  "database.user": "debezium",
  "database.dbname": "shop",
  "topic.prefix": "shop",
  "plugin.name": "pgoutput",
  "table.include.list": "shop.orders,shop.order_lines",
  "decimal.handling.mode": "double"
}
```

The last line is there because of the first message. With the defaults an update of an order arrives like
this:

```json
{"before": null,
 "after": {"id": 1, "customer_id": 1, "email": "a@example.com", "iban": "DE02120300000000202051",
           "status": "new", "address": "Nebenstr. 2, 10115 Berlin",
           "instructions": "__debezium_unavailable_value", "remark": "",
           "total": "B88=", "deliver_on": 20760, "archived": false, "created_at": 1798709422762171},
 "op": "u"}
```

`total` is 19.99 as the bytes of a decimal, `deliver_on` is a number of days. `decimal.handling.mode=double`
is the answer one finds first, and it makes `total` readable. The consumers derive from each row what the
application used to tell them:

```python
def loyalty(cur, msg):
    op, before, after = change(msg)
    if op in ("c", "r") and after["status"] == "new":
        services.book(cur, after["customer_id"], after["id"], int(after["total"] * 100))
    elif op == "u" and after["status"] == "cancelled":
        services.book(cur, after["customer_id"], after["id"], -int(after["total"] * 100))
```

Orders, cancellations and new addresses arrive. Five checks fail:

| What happens | Old application | First port |
|---|---|---|
| An order of 19.99 (`c03`) | 1,999 cents of turnover | 1,998: `total` is a double now, and `19.99 * 100` is 1998.9999999999998 |
| A new address for an order with three kilobytes of instructions for the driver (`c06`) | the instructions stay | the shipment says `__debezium_unavailable_value`: PostgreSQL does not log a large value that did not change, and `before` is empty |
| The desk writes a remark on a cancelled order (`c07`) | nothing | a second cancellation mail, and the 40 EUR are taken back a second time: the turnover of the customer is -40 EUR |
| The archive job marks five old orders, two of them cancelled (`c08`) | nothing | two more cancellation mails, and 40 EUR of turnover where 120 EUR were booked |
| An order without a postcode, which shipping does not take (`c13`) | refused at the desk | the consumer of shipping ends on it, is started again and reads it again; 25 of the next 30 orders had no complete shipment after 20 s |

`c07` and `c08` are the same mistake. The consumer cannot see what changed, only what the row looks like
afterwards, so every update of a cancelled order is a cancellation.

The four checks of the pipeline, and the day of the change:

| | First port | Finished version |
|---|---|---|
| Kafka Connect is killed and started again (`p01`) | the order is confirmed twice | the event is in the topic twice, the mail is queued once |
| The IBAN stays in the database (`p02`) | it is in the messages of `shop.orders` | no message carries it |
| What the connector may read (`p03`) | everything: it connects as a superuser and creates a publication `FOR ALL TABLES` | one table, through a publication for that table |
| Nobody orders, the application writes 40 MB into its audit log (`p04`) | the slot still holds 45 MB of write-ahead log after 45 s | released |
| The pipeline starts on a database with 30 orders (`h01`) | the snapshot is read as 25 new orders: 25 confirmations again, 1,250 EUR of turnover instead of 625 | nothing is repeated |
| An order between the release and the start of the connector (`h02`) | handled, by the snapshot | handled, because the slot was created first |

### The first day

`scripts/day.py` starts with 400 orders made by the old application, 40 of them cancelled. Then 1,340
operations run: 999 orders, 82 cancellations, 150 new addresses, 109 remarks. In the middle the Kafka Connect
worker is killed and started again, and at the end the archive job runs. The same day runs under the old
application, and the tables of the three parts are compared.

| | Old application | First port | Finished version |
|---|---|---|---|
| Shipments | 1,399 | 1,399 | 1,399 |
| Shipments that differ | | 40, all with the placeholder as instructions | 0 |
| Shipments a reader saw without address or lines | 0 | 997 | 0 |
| Mails queued | 1,517 | 2,124 | 1,517 |
| Mails too many | | 607, of them 409 for orders from before the change | 0 |
| Customers with another turnover | | 262 of 296 | 0 |
| Turnover booked | 223,850.83 EUR | 288,082.28 EUR | 223,850.83 EUR |
| Messages in the topics | | 6,155, of them 551 a second time | 1,400, of them 183 a second time |
| Order to shipment, median of 35 orders | same transaction | 505 ms | 606 ms |
| Order to shipment, longest | | 4,755 ms | 4,190 ms |

How many messages come a second time depends on the moment of the kill, so the numbers of the first port differ
from run to run. The finished version got 183 events twice and left the tables the old application left.

A shipment "seen without address or lines" is what somebody in the warehouse gets who prints the open
shipments while the day runs. An order and its lines are two tables and therefore two topics. The consumer has
the shipment before it has the lines, or the other way round.

## The finished version

The application says what happened, in the transaction that made it happen (`after/shop.py`):

```python
def emit(cur, order_id, event_type, payload):
    cur.execute(
        "insert into shop.outbox (aggregatetype, aggregateid, type, payload) values ('order', %s, %s, %s)"
        " returning id",
        (str(order_id), event_type, Jsonb(payload)),
    )
    cur.execute("delete from shop.outbox where id = %s", (cur.fetchone()[0],))
```

The row is deleted at once and the table stays empty. The insert is in the write-ahead log, and that is where
Debezium reads it. `OrderPlaced` carries the lines, the address and the amount in cents, and no IBAN.
`add_remark` and `archive` call `emit` as often as they called the three parts before: never.

```json
{
  "database.user": "cdc",
  "slot.name": "shop_outbox",
  "publication.name": "shop_outbox",
  "publication.autocreate.mode": "disabled",
  "table.include.list": "shop.outbox",
  "snapshot.mode": "no_data",
  "heartbeat.interval.ms": "5000",
  "heartbeat.action.query": "select pg_logical_emit_message(false, 'heartbeat', '')",
  "transforms": "outbox",
  "transforms.outbox.type": "io.debezium.transforms.outbox.EventRouter",
  "transforms.outbox.route.topic.replacement": "shop.events.${routedByValue}",
  "transforms.outbox.table.fields.additional.placement": "type:header:eventType",
  "transforms.outbox.table.expand.json.payload": "true"
}
```

```python
def once(service, handler):
    def handle(cur, msg):
        headers = {k: v.decode() for k, v in msg.headers() or []}
        event_id = headers["id"]
        cur.execute(f"insert into {service}.processed (event_id) values (%s) on conflict do nothing", (event_id,))
        if cur.rowcount == 0:
            return  # delivered before
        handler(cur, event_id, headers["eventType"], json.loads(msg.value()))
    return handle
```

- **One event per order, with its lines.** The key of the message is the order number, so the events of one
  order stay in order (`c10`, `c11`). A reader never saw half a shipment.
- **The event id is stored with the work.** `shipping.processed`, `loyalty.processed` and `mail.processed`
  are written in the transaction that creates the shipment, books the turnover or queues the mail.
- **The slot is created before the application is released** (`db/after.sql`). A row that is inserted and
  deleted in one transaction is in no snapshot. What the application writes before the slot exists is gone.
  With the slot in place, `snapshot.mode=no_data` is right, and the history is not replayed (`h01`).
- **The connector has a role of its own**: `cdc` may replicate and read `shop.outbox`. The publication is
  created by the database administrator, for this table and for inserts.
- **`heartbeat.interval.ms` alone did not release the write-ahead log.** With a publication for one quiet
  table the connector receives nothing it could confirm, and the slot held the 45 MB in the finished version
  as well, in a run on the development machine. With `heartbeat.action.query` the connector writes a logical decoding message every five seconds,
  receives it and confirms it (`p04`).
- **An order shipping refuses is parked** in `shipping.rejected`, and the consumer goes on (`c13`).

## Three differences

The old application passes these three checks, the finished version does not.

- **The shipment is not there when the order is (`d01`).** It follows about half a second later; the connector
  asks for changes every 500 ms by default (`poll.interval.ms`). A page that shows the shipment right after
  the order has to cope with that.
- **An order deleted by hand keeps its shipment (`d02`).** Under the old application a foreign key removed the
  shipment with the order. The outbox knows what the application did, and somebody with `psql` is not the
  application. This is the one check the first port passes and the finished version does not: Debezium on the
  table sees the delete, whoever made it.
- **An order without a postcode is accepted (`d03`).** The old application refused it at the desk, because
  shipping refused it in the same transaction. Now the order exists, the customer has a confirmation, and the
  event waits in `shipping.rejected` for somebody to call the customer. A rule that has to refuse at the desk
  has to be known at the desk.

## What is verified, and what is not

Numbers are from GitHub Actions run 52943418774: ubuntu-24.04, PostgreSQL 16.16, OpenJDK 21.0.13, Apache Kafka
4.4.0, Debezium 3.8.0.Final, Python 3.12.16, confluent-kafka 2.12.2.

Not verified:

- **Services.** Shipping, loyalty and mail are three consumer processes that write into schemas of their own
  on the same PostgreSQL server, under roles of their own. There are no three databases and no network between
  them. Mail is a table; nothing was sent.
- **A cluster.** One broker, one Kafka Connect worker, replication factor 1, topics of three partitions, one
  consumer per group. Nothing here says what happens when a broker fails, a partition moves or a second
  instance of a consumer joins.
- **A failover of the database.** A replication slot of PostgreSQL 16 does not move to a standby.
- **Volume.** The day has 1,340 operations and takes half a minute. The delays measured are those of an idle
  machine.
- **A release that changes the event or the table.** No event got a new field, and no column was renamed.
  Consumers of rows depend on the names of the columns; that was not run.
- **Events of different orders.** Only the events of one order are kept in order.
- **A long outage of the connector.** The slot holds the write-ahead log until the connector is back. How much
  disk that may cost, and `max_slot_wal_keep_size`, were not part of any check.
- **Other databases.** MySQL, SQL Server and Oracle have other logs, and Debezium reads them in other ways. The
  placeholder for a large value and the slot belong to PostgreSQL.
- **Another first port.** `first-port/` is one reading of the tutorial. `REPLICA IDENTITY FULL` fills
  `before`, and a consumer could then compare the two rows; that was not run.
- **The interval of Kafka Connect.** The worker stores how far a connector has read every 10 s here, not every
  60 s as by default, so that the checks do not have to wait a minute.

## Run it

```
sudo apt-get install postgresql-16     # or any local PostgreSQL 16; Java 17 or later, Python 3.12
db/setup.sh                            # wal_level = logical, the roles, database shop
./run.sh before                        # 13 + 3 checks, under a second
./run.sh first-port                    # downloads Kafka and Debezium on the first run; fails 12 of 22
./run.sh after                         # fails the 3 differences, on purpose
./run.sh day first-port                # the first day above
pipeline/stop.sh
```

## Pages

- EN: https://legacymodernizationhub.com/cases/monolith-to-event-driven-debezium-cdc/
- DE: https://legacy-modernisierung.de/fallbeispiele/monolith-zu-events-debezium-cdc/
