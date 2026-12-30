#!/usr/bin/env python3
"""A generated month, once under the stored procedures and once under another version, table against table.
    month.py first-port|after
Thirty nights, four stores. Some lines arrive a day or two late, some are corrected or cancelled the day after,
three amounts cannot be read, and one article is sold for five days before somebody enters it."""
import json
import os
import random
import sys
import time
from datetime import date, timedelta
from decimal import Decimal

here = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [os.path.join(here, "..", "harness"), os.path.join(here, "..", "contract")]
from data import STORES, Tills  # noqa: E402
from warehouse import READER, Warehouse  # noqa: E402

FIRST, NIGHTS, PER_STORE = date(2026, 11, 2), 30, 150


def month():
    """The same month every time: for each night, what the tills know by then."""
    rng = random.Random(35)
    tills, held_back, plan = Tills(), {}, []
    events = dict(late=0, corrected=0, cancelled=0, unreadable=0, unknown_article=0)
    for n in range(NIGHTS):
        day = FIRST + timedelta(days=n)
        for line in held_back.pop(n, []):
            tills.lines[line["line_id"]] = line
        for line_id, what in plan:
            if what == "cancel":
                del tills.lines[line_id]
            else:
                tills.lines[line_id]["gross"] = what
        plan = []
        if n == 15:
            tills.articles.append(("A777", "LEBENSMITTEL", Decimal("7.0")))
        for store in STORES:
            for line in tills.sell(day, store, PER_STORE):
                roll = rng.random()
                if roll < 0.02:
                    del tills.lines[line["line_id"]]
                    held_back.setdefault(n + rng.choice((1, 2)), []).append(line)
                    events["late"] += 1
                elif roll < 0.025:
                    plan.append((line["line_id"], f"{rng.randrange(100, 9000) / 100:.2f}".replace(".", ",")))
                    events["corrected"] += 1
                elif roll < 0.028:
                    plan.append((line["line_id"], "cancel"))
                    events["cancelled"] += 1
        if 10 <= n < 15:
            events["unknown_article"] += len(tills.sell(day, "02", 5, first=900, article="A777"))
        if n in (6, 17, 23):
            tills.lines[f"{day:%Y%m%d}-03-0042"]["gross"] = "l4,90"
            events["unreadable"] += 1
        yield day, tills, events


def play(version):
    warehouse = Warehouse(version)
    warehouse.reset()
    red, seconds = [], 0.0
    for day, tills, events in month():
        tills.deliver(warehouse, day)
        night = warehouse.night(day)
        seconds += night.seconds
        if not night.ok:
            red.append(str(day))
    try:
        readable = warehouse.sql("SELECT count(*) FROM dwh.agg_daily_revenue", url=READER)[0][0] > 0
    except Exception as error:  # noqa: BLE001
        readable = str(error).splitlines()[0]
    fact, daily = {row["line_id"]: row for row in warehouse.fact()}, warehouse.daily()
    rejects = sorted(warehouse.sql("SELECT night::text, line_id, reason FROM dwh.rejects"))
    count = "SELECT count(*), count(DISTINCT sold_on) FROM dwh.fact_sales"
    refresh = None
    if version != "before":
        had = warehouse.sql(count)[0]
        warehouse.night(day, extra=["--full-refresh"])
        refresh = {"lines and days before": list(had), "lines and days after": list(warehouse.sql(count)[0])}
    return dict(refresh=refresh, fact=fact, daily=daily, rejects=rejects,
                red=red, seconds=seconds, readable=readable, events=events,
                sold=len(tills.lines))


version = sys.argv[1]
old, new = play("before"), play(version)
missing = [k for k in old["fact"] if k not in new["fact"]]
extra = [k for k in new["fact"] if k not in old["fact"]]
other = [k for k in old["fact"] if k in new["fact"] and old["fact"][k] != new["fact"][k]]
gross = lambda rows: sum(row["gross"] for row in rows)
days = sorted({day for day, _ in list(old["daily"]) + list(new["daily"])})
day_gross = lambda side, day: sum(cell["gross"] for (d, _), cell in side["daily"].items() if d == day)
report = {
    "version": version,
    "nights": NIGHTS,
    "the month": old["events"] | {"lines the tills hold at the end": old["sold"]},
    "procedures": {"red nights": old["red"], "lines": len(old["fact"]), "gross": str(gross(old["fact"].values())),
                   "rejects": len(old["rejects"]), "seconds per night": round(old["seconds"] / NIGHTS, 2)},
    version: {"red nights": new["red"], "lines": len(new["fact"]), "gross": str(gross(new["fact"].values())),
              "rejects": len(new["rejects"]), "seconds per night": round(new["seconds"] / NIGHTS, 2),
              "controlling can read the daily revenue": new["readable"]},
    "against the procedures": {
        "lines missing": len(missing),
        "lines that should be gone": len(extra),
        "lines with other values": len(other),
        "days whose daily revenue differs": sum(1 for day in days if day_gross(old, day) != day_gross(new, day)),
        "days without any daily revenue": sum(1 for day in days if not any(d == day for d, _ in new["daily"])),
        "gross in the daily revenue, difference": str(sum(day_gross(new, day) - day_gross(old, day) for day in days)),
        "rejects equal": old["rejects"] == new["rejects"],
    },
    "the same night once more with --full-refresh, the whole table with the day of October": new["refresh"]}
print(json.dumps(report, indent=1))
same = (not missing and not extra and not other and old["daily"] == new["daily"] and old["rejects"] == new["rejects"]
        and not new["red"] and new["refresh"]["lines and days before"] == new["refresh"]["lines and days after"])
if version == "after" and not same:
    sys.exit("the finished version differs from the procedures")
