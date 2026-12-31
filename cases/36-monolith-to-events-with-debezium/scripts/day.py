#!/usr/bin/env python3
"""The first day after the change, once under the old application and once under a pipeline version.

    day.py first-port | after

The database starts with 400 orders made by the old application. Then the same 1,340 operations run against
both: orders, cancellations, new addresses, remarks. In the middle the Kafka Connect worker is killed and
started again, and at the end the archive job runs. Afterwards the tables of shipping, loyalty and mail are
compared with what the old application left there.
"""
import hashlib
import json
import random
import statistics
import sys
import threading
import time
from datetime import date, timedelta
from pathlib import Path

import psycopg

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT))
from harness.world import ADMIN, World  # noqa: E402

ARTICLES = [("A-100", "12.50"), ("B-200", "15.00"), ("C-300", "19.99"), ("D-400", "7.25"), ("E-500", "4.35"),
            ("F-600", "0.99"), ("G-700", "129.90"), ("H-800", "33.33")]
CITIES = ["10115 Berlin", "20095 Hamburg", "80331 Muenchen", "50667 Koeln", "60311 Frankfurt"]
LONG = "".join(hashlib.md5(str(i).encode()).hexdigest() for i in range(100))


def an_order(rng, customer, deliver_on):
    lines = [(a, rng.randint(1, 4), p) for a, p in rng.sample(ARTICLES, rng.randint(1, 4))]
    instructions = LONG if rng.random() < 0.06 else rng.choice(["", "", "", "Ring twice", "Leave with the neighbour"])
    address = f"{rng.choice(['Hauptstr.', 'Nebenstr.', 'Am Markt'])} {rng.randint(1, 99)}, {rng.choice(CITIES)}"
    return dict(customer_id=customer, email=f"c{customer}@example.com", iban="DE02120300000000202051",
                address=address, lines=lines, deliver_on=deliver_on, instructions=instructions)


def plan():
    """The history and the operations of the day, the same for every run."""
    rng = random.Random(36)
    history = []
    for i in range(400):
        history.append(("order", an_order(rng, rng.randint(1, 300), date(2026, 1, 1) + timedelta(rng.randint(0, 200)))))
    for i in rng.sample(range(1, 401), 40):
        history.append(("cancel", i))
    day, placed, cancelled = [], [], []
    next_id = 401
    for _ in range(1340):
        kind = rng.choices(["order", "cancel", "address", "remark"], [1000, 80, 150, 110])[0]
        if kind == "order" or len(placed) < 20:
            day.append(("order", an_order(rng, rng.randint(1, 300), date(2027, 3, 1) + timedelta(rng.randint(0, 20)))))
            placed.append(next_id)
            next_id += 1
        elif kind == "cancel":
            o = rng.choice(placed)
            day.append(("cancel", o))
            cancelled.append(o)
        elif kind == "address":
            day.append(("address", rng.choice(placed), f"Neue Str. {rng.randint(1, 99)}, {rng.choice(CITIES)}"))
        else:
            # the desk writes remarks on old orders too, and on cancelled ones more often than on others
            o = rng.choice(cancelled) if cancelled and rng.random() < 0.3 else rng.choice(placed + list(range(1, 401)))
            day.append(("remark", o, f"Call {rng.randint(1, 999)}"))
    return history, day


def apply(shop, op):
    if op[0] == "order":
        return shop.place_order(**op[1])
    if op[0] == "cancel":
        shop.cancel_order(op[1])
    elif op[0] == "address":
        shop.change_address(op[1], op[2])
    else:
        shop.add_remark(op[1], op[2])


class Reader(threading.Thread):
    """Somebody in the warehouse who prints the open shipments, all day. Counts those without an address or
    without a single line."""

    def __init__(self):
        super().__init__(daemon=True)
        self.seen, self.done = set(), False

    def run(self):
        with psycopg.connect(ADMIN, autocommit=True) as conn:
            while not self.done:
                self.seen.update(r[0] for r in conn.execute(
                    "select order_id from shipping.shipments s where status = 'open' and (address = '' or not exists"
                    " (select 1 from shipping.shipment_lines l where l.order_id = s.order_id))"))
                time.sleep(0.002)


def run(version, history, day):
    world = World(version)
    world.start(history=lambda shop: [apply(shop, op) for op in history])
    reader = Reader()
    reader.start()
    delays = []
    started = time.time()
    for n, op in enumerate(day):
        result = apply(world.shop, op)
        if op[0] == "order" and n % 25 == 0:
            # how long until the warehouse can see it
            t = time.time()
            world.eventually(lambda: world.shipment(result) and world.shipment(result)["lines"] and world.shipment(result)["address"], 60)
            delays.append(time.time() - t)
        if n == len(day) // 2 and world.pipeline:
            world.kill_connect()
            world.start_connect()
    world.shop.archive(date(2027, 1, 1))
    world.settle(240)
    reader.done = True
    reader.join()
    out = dict(
        seconds=time.time() - started,
        incomplete=len(reader.seen),
        delays=delays,
        shipments={r[0]: r[1:] for r in world.sql(
            "select s.order_id, s.status, s.address, md5(s.instructions), s.deliver_on::text,"
            " (select coalesce(string_agg(line_no || ':' || article || ':' || qty, ',' order by line_no), '')"
            "  from shipping.shipment_lines l where l.order_id = s.order_id)"
            " from shipping.shipments s join shop.orders o on o.id = s.order_id where o.customer_id > 0")},
        placeholder=world.sql("select count(*) from shipping.shipments where instructions = '__debezium_unavailable_value'")[0][0],
        mails={(r[0], r[1]): r[2] for r in world.sql(
            "select order_id, kind, count(*) from mail.queue where recipient <> 'marker@example.com' group by 1, 2")},
        turnover={r[0]: r[1] for r in world.sql("select customer_id, turnover_cents from loyalty.accounts where customer_id > 0")},
        **(delivered(world) if world.pipeline else dict(messages=0, twice=0)),
    )
    world.stop()
    return out


def delivered(world):
    """How many messages the topics of the version hold, and how many of them are there a second time."""
    seen, messages, twice = set(), 0, 0
    for topic, key, value, headers in world.messages():
        if topic not in world.topics() or value is None:
            continue
        messages += 1
        if "id" in headers:
            identity = headers["id"]
        else:
            event = json.loads(value)
            identity = (topic, key, event["op"], event["source"]["lsn"])
        twice += identity in seen
        seen.add(identity)
    return dict(messages=messages, twice=twice)


def eur(cents):
    return f"{cents / 100:,.2f} EUR"


def main():
    version = sys.argv[1]
    history, day = plan()
    counts = {k: sum(1 for op in day if op[0] == k) for k in ("order", "cancel", "address", "remark")}
    print(f"history: 400 orders, 40 cancelled; the day: {counts}")
    old = run("before", history, day)
    new = run(version, history, day)

    wrong = [o for o in old["shipments"] if o in new["shipments"] and new["shipments"][o] != old["shipments"][o]]
    missing = [o for o in old["shipments"] if o not in new["shipments"]]
    extra_mails = sum(max(0, n - old["mails"].get(k, 0)) for k, n in new["mails"].items())
    lost_mails = sum(max(0, n - new["mails"].get(k, 0)) for k, n in old["mails"].items())
    repeated_old = sum(max(0, n - old["mails"].get(k, 0)) for k, n in new["mails"].items() if k[0] <= 400)
    customers = set(old["turnover"]) | set(new["turnover"])
    off = [c for c in customers if old["turnover"].get(c) != new["turnover"].get(c)]
    result = {
        "version": version,
        "operations": len(day),
        "shipments": len(old["shipments"]),
        "shipments_missing": len(missing),
        "shipments_different": len(wrong),
        "shipments_with_placeholder": new["placeholder"],
        "shipments_seen_incomplete": new["incomplete"],
        "mails_old": sum(old["mails"].values()),
        "mails_new": sum(new["mails"].values()),
        "mails_too_many": extra_mails,
        "mails_too_many_for_orders_before_the_change": repeated_old,
        "mails_missing": lost_mails,
        "customers": len(customers),
        "customers_with_other_turnover": len(off),
        "turnover_old_cents": sum(old["turnover"].values()),
        "turnover_new_cents": sum(new["turnover"].values()),
        "messages_in_topics": new["messages"],
        "messages_delivered_twice": new["twice"],
        "delay_median_ms": round(statistics.median(new["delays"]) * 1000),
        "delay_max_ms": round(max(new["delays"]) * 1000),
        "delay_samples": len(new["delays"]),
        "seconds_old": round(old["seconds"], 1),
        "seconds_new": round(new["seconds"], 1),
    }
    (ROOT / "scripts" / f"day-{version}.result.json").write_text(json.dumps(result, indent=1))
    print(f"\n{'':44}{'old application':>18}{version:>18}")
    rows = [
        ("Shipments", result["shipments"], result["shipments"] - result["shipments_missing"]),
        ("Shipments that differ", "", result["shipments_different"]),
        ("  with a placeholder as instructions", "", result["shipments_with_placeholder"]),
        ("Shipments a reader saw incomplete", old["incomplete"], result["shipments_seen_incomplete"]),
        ("Mails queued", result["mails_old"], result["mails_new"]),
        ("Mails too many", "", result["mails_too_many"]),
        ("  for orders from before the change", "", result["mails_too_many_for_orders_before_the_change"]),
        ("Mails missing", "", result["mails_missing"]),
        ("Customers with another turnover", "", f"{len(off)} of {len(customers)}"),
        ("Turnover booked", eur(result["turnover_old_cents"]), eur(result["turnover_new_cents"])),
        ("Order to shipment, median", "same transaction", f"{result['delay_median_ms']} ms"),
        ("Order to shipment, longest", "", f"{result['delay_max_ms']} ms"),
        ("Messages in the topics", "", result["messages_in_topics"]),
        ("  of them a second time", "", result["messages_delivered_twice"]),
        ("The day took", f"{result['seconds_old']} s", f"{result['seconds_new']} s"),
    ]
    for label, a, b in rows:
        print(f"{label:44}{str(a):>18}{str(b):>18}")

    differences = (len(wrong) + len(missing) + extra_mails + lost_mails + len(off) + new["incomplete"])
    if version == "after" and differences:
        sys.exit("the finished version must leave the same tables as the old application")
    if version != "after" and not differences:
        sys.exit("the first port left the same tables as the old application: the measurement shows nothing")


if __name__ == "__main__":
    main()
