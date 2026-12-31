"""The three consumers of the finished version. Usage: consumers.py shipping|loyalty|mail

They read the events the application wrote. An event has an id, and a consumer handles an id once: the id is
stored in the transaction that does the work.
"""
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from common import services  # noqa: E402
from common.consumer import PREFIX, run  # noqa: E402

TOPIC = f"{PREFIX}.events.order"


def once(service, handler):
    def handle(cur, msg):
        headers = {k: v.decode() for k, v in msg.headers() or []}
        event_id = headers["id"]
        cur.execute(f"insert into {service}.processed (event_id) values (%s) on conflict do nothing", (event_id,))
        if cur.rowcount == 0:
            return  # delivered before
        handler(cur, event_id, headers["eventType"], json.loads(msg.value()))
    return handle


def shipping(cur, event_id, event_type, e):
    if event_type == "OrderPlaced":
        try:
            services.create_shipment(
                cur, e["order_id"], e["address"], e["instructions"], e["deliver_on"],
                [(line["line_no"], line["article"], line["qty"]) for line in e["lines"]],
            )
        except services.Refused as refused:
            # the order exists and the customer has a confirmation: somebody has to call them
            cur.execute(
                "insert into shipping.rejected (event_id, order_id, reason) values (%s, %s, %s)",
                (event_id, e["order_id"], str(refused)),
            )
    elif event_type == "AddressChanged":
        services.change_address(cur, e["order_id"], e["address"])
    elif event_type == "OrderCancelled":
        services.cancel_shipment(cur, e["order_id"])


def loyalty(cur, event_id, event_type, e):
    if event_type == "OrderPlaced":
        services.book(cur, e["customer_id"], e["order_id"], e["total_cents"])
    elif event_type == "OrderCancelled":
        services.book(cur, e["customer_id"], e["order_id"], -e["total_cents"])


def mail(cur, event_id, event_type, e):
    if event_type == "OrderPlaced":
        services.queue_mail(cur, e["order_id"], "confirmation", e["email"])
    elif event_type == "OrderCancelled":
        services.queue_mail(cur, e["order_id"], "cancellation", e["email"])


if __name__ == "__main__":
    service = sys.argv[1]
    run(service, [TOPIC], once(service, globals()[service]))
