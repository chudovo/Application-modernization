"""The shop of the first port: the application of before/ with the calls to shipping, loyalty and mail
taken out. Nothing was added. Debezium reads the two tables, and three consumers react to the rows.
"""
from decimal import Decimal

import psycopg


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
        return order_id

    def cancel_order(self, order_id):
        with self.conn.transaction(), self.conn.cursor() as cur:
            cur.execute(
                "update shop.orders set status = 'cancelled' where id = %s and status = 'new'"
                " returning id",
                (order_id,),
            )
            return cur.fetchone() is not None

    def change_address(self, order_id, address):
        with self.conn.transaction(), self.conn.cursor() as cur:
            cur.execute("update shop.orders set address = %s where id = %s and status = 'new'", (address, order_id))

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
