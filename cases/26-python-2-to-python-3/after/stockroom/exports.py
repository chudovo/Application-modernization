import csv
import io
import os

from . import db, legacy

# The accounting import takes the columns of stock.csv by position. This is the order in which
# a dict of Python 2.7 happened to return these five keys. Python 3 would return them as written.
STOCK_COLUMNS = ('sku', 'per_box', 'name', 'value', 'stock')


def stock_csv() -> str:
    with db.connection() as conn:
        rows = conn.execute('SELECT * FROM items ORDER BY sku').fetchall()
    out = io.StringIO()
    writer = csv.DictWriter(out, STOCK_COLUMNS, lineterminator='\n')
    writer.writeheader()
    for row in rows:
        writer.writerow({
            'sku': row['sku'],
            'name': row['name'],
            'stock': row['stock'],
            'per_box': row['per_box'],
            'value': legacy.value_text(row['stock'], row['price_cents']),
        })
    return out.getvalue()


def customers_fixed_width() -> bytes:
    """One record of 66 bytes and a line feed per customer, for the label printer.
    The printer cuts by position in bytes, so the record is built from bytes."""
    with db.connection() as conn:
        rows = conn.execute('SELECT * FROM customers ORDER BY id').fetchall()
    records = []
    for row in rows:
        records.append(b'%06d%b%b%010d\n' % (
            row['id'], legacy.field(row['name'], 30), legacy.field(row['city'], 20),
            row['credit_limit_cents'] or 0))
    return b''.join(records)


def receive_delivery(delivery: dict) -> dict:
    """The supplier's system posts JSON; every line goes to stock and to the goods received file."""
    received = 0
    with db.connection() as conn, open(db.path('deliveries.csv'), 'a', encoding='utf-8', newline='') as log:
        writer = csv.writer(log, lineterminator='\n')
        for line in delivery['lines']:
            conn.execute('UPDATE items SET stock = stock + ? WHERE sku = ?', (line['qty'], line['sku']))
            writer.writerow([line['sku'], line['qty'], line.get('note', '')])
            received += line['qty']
    return {'received': received}


def deliveries_csv() -> bytes:
    if not os.path.exists(db.path('deliveries.csv')):
        return b''
    with open(db.path('deliveries.csv'), 'rb') as log:
        return log.read()
