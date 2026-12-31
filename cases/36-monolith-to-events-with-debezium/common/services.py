"""What shipping, loyalty and mail do when an order is placed, changed or cancelled.

Before, the application calls these functions inside the transaction of the order. In the two pipeline
versions three consumers call them, each in a transaction of its own.
"""
import re


class Refused(Exception):
    """Shipping does not take the order."""


# shipping -------------------------------------------------------------------------------------------------

def check_address(order_id, address):
    if not re.search(r"\b\d{5}\b", address):
        raise Refused(f"order {order_id}: no postcode in the address, the carrier does not take it")


def create_shipment(cur, order_id, address, instructions, deliver_on, lines):
    check_address(order_id, address)
    cur.execute(
        "insert into shipping.shipments (order_id, status, address, instructions, deliver_on)"
        " values (%s, 'open', %s, %s, %s)",
        (order_id, address, instructions, deliver_on),
    )
    for line_no, article, qty in lines:
        cur.execute(
            "insert into shipping.shipment_lines (order_id, line_no, article, qty) values (%s, %s, %s, %s)",
            (order_id, line_no, article, qty),
        )


def change_address(cur, order_id, address):
    cur.execute(
        "update shipping.shipments set address = %s where order_id = %s and status = 'open'", (address, order_id)
    )


def cancel_shipment(cur, order_id):
    cur.execute("update shipping.shipments set status = 'cancelled' where order_id = %s", (order_id,))


# loyalty --------------------------------------------------------------------------------------------------

def book(cur, customer_id, order_id, cents):
    cur.execute(
        "insert into loyalty.bookings (customer_id, order_id, cents) values (%s, %s, %s)",
        (customer_id, order_id, cents),
    )
    cur.execute(
        "insert into loyalty.accounts as a (customer_id, turnover_cents) values (%s, %s)"
        " on conflict (customer_id) do update set turnover_cents = a.turnover_cents + excluded.turnover_cents",
        (customer_id, cents),
    )


# mail -----------------------------------------------------------------------------------------------------

def queue_mail(cur, order_id, kind, recipient):
    cur.execute("insert into mail.queue (order_id, kind, recipient) values (%s, %s, %s)", (order_id, kind, recipient))
