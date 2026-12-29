#!/usr/bin/env python3
"""Writes the totals of one day per store into the table daily."""
from etl import database, day_argument

day = day_argument()
con = database()
con.execute("DELETE FROM daily WHERE day = ?", (day,))
con.execute("""INSERT INTO daily (day, store, receipts, revenue_cents)
               SELECT day, store, COUNT(*), SUM(amount_cents) FROM sales WHERE day = ? GROUP BY day, store""", (day,))
con.commit()
