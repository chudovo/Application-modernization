"""The shop before: one application, one transaction per order.

Placing an order creates the shipment, books the turnover of the customer and queues the confirmation mail,
all in the transaction that saves the order. If one of them refuses, there is no order.
"""
import sys
from decimal import Decimal
from pathlib import Path

import psycopg

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from common import services  # noqa: E402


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
            services.create_shipment(
                cur, order_id, address, instructions, deliver_on,
                [(n, article, qty) for n, (article, qty, _) in enumerate(lines, 1)],
            )
            services.book(cur, customer_id, order_id, int(total * 100))
            services.queue_mail(cur, order_id, "confirmation", email)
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
            services.cancel_shipment(cur, order_id)
            services.book(cur, customer_id, order_id, -int(total * 100))
            services.queue_mail(cur, order_id, "cancellation", email)
        return True

    def change_address(self, order_id, address):
        with self.conn.transaction(), self.conn.cursor() as cur:
            cur.execute("update shop.orders set address = %s where id = %s and status = 'new'", (address, order_id))
            if cur.rowcount:
                services.change_address(cur, order_id, address)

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
