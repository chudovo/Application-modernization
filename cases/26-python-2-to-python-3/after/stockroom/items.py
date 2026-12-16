from . import db
from .errors import NotFound


def describe(row) -> dict:
    return {
        'sku': row['sku'],
        'name': row['name'],
        'stock': row['stock'],
        'per_box': row['per_box'],
        'price_cents': row['price_cents'],
        # full boxes on the shelf, and what lies next to them
        'boxes': row['stock'] // row['per_box'],
        'loose': row['stock'] % row['per_box'],
    }


def list_items() -> list[dict]:
    with db.connection() as conn:
        return [describe(row) for row in conn.execute('SELECT * FROM items ORDER BY sku')]


def get_item(sku: str) -> dict:
    with db.connection() as conn:
        row = conn.execute('SELECT * FROM items WHERE sku = ?', (sku,)).fetchone()
    if row is None:
        raise NotFound('No such item')
    return describe(row)
