# -*- coding: utf-8 -*-
from . import db


def describe(row):
    return {
        'sku': row['sku'],
        'name': row['name'],
        'stock': row['stock'],
        'per_box': row['per_box'],
        'price_cents': row['price_cents'],
        # full boxes on the shelf, and what lies next to them
        'boxes': row['stock'] / row['per_box'],
        'loose': row['stock'] % row['per_box'],
    }


def list_items():
    conn = db.connect()
    rows = conn.execute('SELECT * FROM items ORDER BY sku').fetchall()
    conn.close()
    return list(map(describe, rows))


def get_item(sku):
    conn = db.connect()
    row = conn.execute('SELECT * FROM items WHERE sku = ?', (sku,)).fetchone()
    conn.close()
    if row is None:
        return None
    return describe(row)
