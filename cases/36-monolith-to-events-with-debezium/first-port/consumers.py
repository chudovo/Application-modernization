"""The three consumers of the first port. Usage: consumers.py shipping|loyalty|mail

They read the change events of shop.orders and shop.order_lines and derive from each row what the application
used to tell them in a function call.
"""
import json
import sys
from datetime import date, timedelta
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from common import services  # noqa: E402
from common.consumer import PREFIX, run  # noqa: E402

ORDERS = f"{PREFIX}.shop.orders"
LINES = f"{PREFIX}.shop.order_lines"


def change(msg):
    """(op, before, after) of a change event, or None for the empty message that follows a delete."""
    if msg.value() is None:
        return None
    event = json.loads(msg.value())
    return event["op"], event["before"], event["after"]


def shipping(cur, msg):
    c = change(msg)
    if c is None:
        return
    op, before, after = c
    if msg.topic() == LINES:
        if op == "d":
            return
        # the lines of an order are another topic: the shipment may not be there yet
        cur.execute(
            "insert into shipping.shipments (order_id, status, address, instructions) values (%s, 'open', '', '')"
            " on conflict do nothing",
            (after["order_id"],),
        )
        cur.execute(
            "insert into shipping.shipment_lines (order_id, line_no, article, qty) values (%s, %s, %s, %s)"
            " on conflict (order_id, line_no) do update set article = excluded.article, qty = excluded.qty",
            (after["order_id"], after["line_no"], after["article"], after["qty"]),
        )
        return
    if op == "d":
        cur.execute("delete from shipping.shipments where order_id = %s", (before["id"],))
    elif after["status"] == "cancelled":
        services.cancel_shipment(cur, after["id"])
    else:
        services.check_address(after["id"], after["address"])
        cur.execute(
            "insert into shipping.shipments (order_id, status, address, instructions, deliver_on)"
            " values (%s, 'open', %s, %s, %s)"
            " on conflict (order_id) do update set address = excluded.address,"
            " instructions = excluded.instructions, deliver_on = excluded.deliver_on",
            # a date arrives as the number of days since 1970
            (after["id"], after["address"], after["instructions"], date(1970, 1, 1) + timedelta(after["deliver_on"])),
        )


def loyalty(cur, msg):
    c = change(msg)
    if c is None:
        return
    op, before, after = c
    if op in ("c", "r") and after["status"] == "new":
        services.book(cur, after["customer_id"], after["id"], int(after["total"] * 100))
    elif op == "u" and after["status"] == "cancelled":
        services.book(cur, after["customer_id"], after["id"], -int(after["total"] * 100))


def mail(cur, msg):
    c = change(msg)
    if c is None:
        return
    op, before, after = c
    if op in ("c", "r") and after["status"] == "new":
        services.queue_mail(cur, after["id"], "confirmation", after["email"])
    elif op == "u" and after["status"] == "cancelled":
        services.queue_mail(cur, after["id"], "cancellation", after["email"])


if __name__ == "__main__":
    service = sys.argv[1]
    run(service, [ORDERS, LINES] if service == "shipping" else [ORDERS], globals()[service])
