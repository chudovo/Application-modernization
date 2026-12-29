#!/usr/bin/env python3
"""The daily report: a file for accounting, and the same numbers as a mail: report.py YYYY-MM-DD RECIPIENT"""
import sys

from etl import database, day_argument, euros, stores
from notify import send

day = day_argument()
totals = dict((store, (receipts, revenue)) for store, receipts, revenue in database().execute(
    "SELECT store, receipts, revenue_cents FROM daily WHERE day = ?", (day,)))

lines = ["Tagesumsatz %s.%s.%s" % (day[8:10], day[5:7], day[0:4]), ""]
rows = ["store;name;receipts;revenue"]
for store, name in stores():
    if store in totals:
        receipts, revenue = totals[store]
        lines.append("%s %-12s%4d Belege %12s EUR" % (store, name, receipts, euros(revenue)))
        rows.append("%s;%s;%d;%s" % (store, name, receipts, euros(revenue)))
    else:
        lines.append("%s %-12s     keine Daten" % (store, name))
        rows.append("%s;%s;;" % (store, name))
lines.append("   %-12s%4d Belege %12s EUR" % ("Summe", sum(t[0] for t in totals.values()),
                                              euros(sum(t[1] for t in totals.values()))))

with open("reports/daily-%s.csv" % day, "w", encoding="utf-8") as f:
    f.write("\n".join(rows) + "\n")
print("\n".join(lines))
if len(sys.argv) > 2:
    send(sys.argv[2], lines[0], "\n".join(lines) + "\n")
