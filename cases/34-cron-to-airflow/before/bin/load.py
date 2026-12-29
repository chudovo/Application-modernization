#!/usr/bin/env python3
"""Loads the till exports of one day from work/ into the table sales. Without an argument: yesterday."""
import csv
import glob
import os
import shutil

from etl import cents, database, day_argument

day = day_argument()
files = sorted(glob.glob("work/sales-*-%s.csv" % day.replace("-", "")))
con = database()

for path in files:
    store = os.path.basename(path).split("-")[1]
    with open(path, encoding="utf-8", newline="") as f:
        lines = list(csv.reader(f, delimiter=";"))
    for number, line in enumerate(lines[1:], start=2):
        if len(line) != 3:
            raise ValueError("%s, Zeile %d: %s" % (path, number, ";".join(line)))
        receipt, time, amount = line
        con.execute("INSERT INTO sales (day, store, receipt, time, amount_cents) VALUES (?, ?, ?, ?, ?)",
                    (day, store, receipt, time, cents(amount)))
    con.commit()

# into the archive only when the whole day is in
for path in files:
    shutil.move(path, "archive/")
