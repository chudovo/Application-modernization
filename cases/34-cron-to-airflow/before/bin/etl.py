"""What the Python scripts share."""
import os
import sqlite3
import sys
from datetime import datetime, timedelta


def now():
    """The current moment in the time zone of the server. A seam for the tests: the file .clock."""
    if os.path.exists(".clock"):
        with open(".clock") as f:
            return datetime.fromisoformat(f.read().strip().replace("Z", "+00:00")).astimezone()
    return datetime.now().astimezone()


def day_argument():
    """The day to work on: the first argument, or yesterday."""
    if len(sys.argv) > 1:
        return sys.argv[1]
    return (now().date() - timedelta(days=1)).isoformat()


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
