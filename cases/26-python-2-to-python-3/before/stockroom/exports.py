# -*- coding: utf-8 -*-
import csv
import os
import StringIO

import db


def stock_csv():
    """Read every night by the accounting import, which takes the columns by position."""
    conn = db.connect()
    rows = conn.execute('SELECT * FROM items ORDER BY sku').fetchall()
    conn.close()
    out = StringIO.StringIO()
    writer = csv.writer(out, lineterminator='\n')
    header_written = False
    for row in rows:
        price = row['price_cents'] / 100.0
        line = {
            'sku': row['sku'],
            'name': row['name'],
            'stock': row['stock'],
            'per_box': row['per_box'],
            'value': '%s' % (row['stock'] * price),
        }
        if not header_written:
            writer.writerow(line.keys())
            header_written = True
        writer.writerow(line.values())
    return out.getvalue()


def customers_fixed_width():
    """One record of 66 bytes and a line feed per customer, for the label printer."""
    conn = db.connect()
    rows = conn.execute('SELECT * FROM customers ORDER BY id').fetchall()
    conn.close()
    lines = []
    for row in rows:
        lines.append('%06d%-30s%-20s%010d\n' % (
            row['id'], row['name'], row['city'], row['credit_limit_cents'] or 0))
    return ''.join(lines)


def utf8(value):
    return unicode(value).encode('utf-8')


def receive_delivery(delivery):
    """The supplier's system posts JSON; every line goes to stock and to the goods received file."""
    conn = db.connect()
    received = 0
    log = open(db.path('deliveries.csv'), 'ab')
    writer = csv.writer(log, lineterminator='\n')
    for line in delivery['lines']:
        conn.execute('UPDATE items SET stock = stock + ? WHERE sku = ?', (line['qty'], line['sku']))
        writer.writerow([utf8(line['sku']), utf8(line['qty']), utf8(line.get('note', ''))])
        received += line['qty']
    log.close()
    conn.commit()
    conn.close()
    return {'received': received}


def deliveries_csv():
    if not os.path.exists(db.path('deliveries.csv')):
        return ''
    return open(db.path('deliveries.csv'), 'rb').read()
