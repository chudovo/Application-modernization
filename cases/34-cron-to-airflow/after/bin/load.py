#!/usr/bin/env python3
"""Loads the till exports of one day from work/ into the table sales.

Every export is one transaction that replaces what the table holds for that store and day, so a second attempt
loads nothing twice. An export that cannot be read stays in work/, the others are loaded, and the exit code says
that the day is not complete."""
import csv
import glob
import os
import sys

from etl import cents, database, day_argument

day = day_argument()
con = database()
unreadable = 0

for path in sorted(glob.glob("work/sales-*-%s.csv" % day.replace("-", ""))):
    store = os.path.basename(path).split("-")[1]
    with open(path, encoding="utf-8", newline="") as f:
        lines = list(csv.reader(f, delimiter=";"))
    rows = []
    for number, line in enumerate(lines[1:], start=2):
        if len(line) != 3:
            print("%s, Zeile %d: %s" % (path, number, ";".join(line)))
            break
        receipt, time, amount = line
        rows.append((day, store, receipt, time, cents(amount)))
    else:
        with con:
            con.execute("DELETE FROM sales WHERE day = ? AND store = ?", (day, store))
            con.executemany("INSERT INTO sales (day, store, receipt, time, amount_cents) VALUES (?, ?, ?, ?, ?)", rows)
        os.replace(path, os.path.join("archive", os.path.basename(path)))
        continue
    unreadable += 1

sys.exit(1 if unreadable else 0)
