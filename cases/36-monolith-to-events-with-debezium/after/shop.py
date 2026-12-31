"""The shop after: the application says what happened, in the transaction that made it happen.

Every operation that somebody else has to know about writes one row into shop.outbox and deletes it again in
the same transaction. The table stays empty. The insert is in the write-ahead log, and Debezium reads it there.
Operations nobody else is interested in (a remark, the archive job) write no event.
"""
from decimal import Decimal

import psycopg
from psycopg.types.json import Jsonb


def emit(cur, order_id, event_type, payload):
    cur.execute(
        "insert into shop.outbox (aggregatetype, aggregateid, type, payload) values ('order', %s, %s, %s)"
        " returning id",
        (str(order_id), event_type, Jsonb(payload)),
    )
    cur.execute("delete from shop.outbox where id = %s", (cur.fetchone()[0],))


class Shop:
    def __init__(self, dsn="postgresql://shop:shop@localhost:5432/shop"):
        self.conn = psycopg.connect(dsn)

    def place_order(self, customer_id, email, iban, address, lines, deliver_on, instructions=""):
        """lines: (article, qty, price as text). Returns the order number."""
        total = sum(Decimal(price) * qty for _, qty, price in lines)
        with self.conn.transaction(), self.conn.cursor() as cur:
            cur.execute(
                "insert into shop.orders (customer_id, email, iban, address, instructions, total, deliver_on)"
                " values (%s, %s, %s, %s, %s, %s, %s) returning id",
                (customer_id, email, iban, address, instructions, total, deliver_on),
            )
            order_id = cur.fetchone()[0]
            for line_no, (article, qty, price) in enumerate(lines, 1):
                cur.execute(
                    "insert into shop.order_lines (order_id, line_no, article, qty, price) values (%s, %s, %s, %s, %s)",
                    (order_id, line_no, article, qty, Decimal(price)),
                )
            emit(cur, order_id, "OrderPlaced", {
                "order_id": order_id,
                "customer_id": customer_id,
                "email": email,
                "address": address,
                "instructions": instructions,
                "deliver_on": str(deliver_on),
                "total_cents": int(total * 100),
                "lines": [
                    {"line_no": n, "article": article, "qty": qty} for n, (article, qty, _) in enumerate(lines, 1)
                ],
            })
        return order_id

    def cancel_order(self, order_id):
        with self.conn.transaction(), self.conn.cursor() as cur:
            cur.execute(
                "update shop.orders set status = 'cancelled' where id = %s and status = 'new'"
                " returning customer_id, email, total",
                (order_id,),
            )
            row = cur.fetchone()
            if row is None:
                return False
            customer_id, email, total = row
            emit(cur, order_id, "OrderCancelled", {
                "order_id": order_id, "customer_id": customer_id, "email": email, "total_cents": int(total * 100),
            })
        return True

    def change_address(self, order_id, address):
        with self.conn.transaction(), self.conn.cursor() as cur:
            cur.execute("update shop.orders set address = %s where id = %s and status = 'new'", (address, order_id))
            if cur.rowcount:
                emit(cur, order_id, "AddressChanged", {"order_id": order_id, "address": address})

    def add_remark(self, order_id, text):
        """A note for the desk. Nobody else is interested."""
        with self.conn.transaction():
            self.conn.execute("update shop.orders set remark = %s where id = %s", (text, order_id))

    def archive(self, delivered_before):
        """The nightly job: orders delivered long ago disappear from the lists of the desk."""
        with self.conn.transaction():
            return self.conn.execute(
                "update shop.orders set archived = true where deliver_on < %s and not archived", (delivered_before,)
            ).rowcount
