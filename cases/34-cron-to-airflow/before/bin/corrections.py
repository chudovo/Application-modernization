#!/usr/bin/env python3
"""Applies the corrections the stores send until five in the morning: a receipt and its new amount."""
import csv
import glob
import os
import shutil

from etl import cents, database, day_argument

day = day_argument()
con = database()

for path in sorted(glob.glob("incoming/corrections-*-%s.csv" % day.replace("-", ""))):
    store = os.path.basename(path).split("-")[1]
    with open(path, encoding="utf-8", newline="") as f:
        lines = list(csv.reader(f, delimiter=";"))
    for receipt, amount in lines[1:]:
        found = con.execute("UPDATE sales SET amount_cents = ? WHERE day = ? AND store = ? AND receipt = ?",
                            (cents(amount), day, store, receipt)).rowcount
        if not found:
            print("Korrektur ohne Beleg: %s, Beleg %s" % (path, receipt))
    con.commit()
    shutil.move(path, "archive/")
