"""What the Python scripts share."""
import os
import sqlite3
import sys


def day_argument():
    """The day to work on. Always an argument: the run knows which night it belongs to, the clock does not."""
    if len(sys.argv) < 2:
        sys.exit("usage: %s YYYY-MM-DD" % os.path.basename(sys.argv[0]))
    os.chdir(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
    return sys.argv[1]


def database():
    return sqlite3.connect("db/sales.db")


def cents(text):
    """'1.234,50' -> 123450"""
    euros, _, rest = text.replace(".", "").partition(",")
    return int(euros) * 100 + int((rest + "00")[:2])


def euros(value):
    """123450 -> '1.234,50'"""
    whole = f"{value // 100:,}".replace(",", ".")
    return f"{whole},{value % 100:02d}"


def stores():
    with open("etc/stores.csv", encoding="utf-8") as f:
        return [line.rstrip("\n").split(";") for line in f if line.strip()]
