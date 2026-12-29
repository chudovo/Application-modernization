#!/usr/bin/env python3
"""Applies the corrections the stores send until five in the morning: a receipt and its new amount.

The corrections of a day are kept in archive/ and all of them are applied on every start, so a night that is
loaded again gets its corrections again."""
import csv
import glob
import os

from etl import cents, database, day_argument

day = day_argument()
con = database()
pattern = "corrections-*-%s.csv" % day.replace("-", "")

for path in glob.glob(os.path.join("incoming", pattern)):
    os.replace(path, os.path.join("archive", os.path.basename(path)))

for path in sorted(glob.glob(os.path.join("archive", pattern))):
    store = os.path.basename(path).split("-")[1]
    with open(path, encoding="utf-8", newline="") as f:
        lines = list(csv.reader(f, delimiter=";"))
    with con:
        for receipt, amount in lines[1:]:
            found = con.execute("UPDATE sales SET amount_cents = ? WHERE day = ? AND store = ? AND receipt = ?",
                                (cents(amount), day, store, receipt)).rowcount
            if not found:
                print("Korrektur ohne Beleg: %s, Beleg %s" % (path, receipt))
