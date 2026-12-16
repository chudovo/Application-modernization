# -*- coding: utf-8 -*-
import datetime

from . import db


class Conflict(Exception):
    pass


def whole_number(text, what):
    try:
        return int(text)
    except ValueError:
        raise ValueError('%s must be a whole number' % what)


def discount_cents(net_cents, percent):
    return int(round(net_cents * percent / 100.0))


def create(customer_id, sku, qty, discount):
    qty = whole_number(qty, 'Quantity')
    percent = whole_number(discount, 'Discount')
    if qty < 1:
        raise ValueError('Quantity must be at least 1')
    if percent < 0 or percent > 50:
        raise ValueError('Discount must be between 0 and 50')

    conn = db.connect()
    customer = conn.execute('SELECT * FROM customers WHERE id = ?', (customer_id,)).fetchone()
    item = conn.execute('SELECT * FROM items WHERE sku = ?', (sku,)).fetchone()
    if customer is None or item is None:
        conn.close()
        raise ValueError('Unknown customer or item')
    if qty > item['stock']:
        conn.close()
        raise Conflict('Not enough stock, %d left' % item['stock'])

    net = qty * item['price_cents']
    discount = discount_cents(net, percent)
    total = net - discount
    # an order above the credit limit waits for the sales manager
    needs_approval = total > customer['credit_limit_cents']

    today = datetime.date.today().isoformat()
    cursor = conn.execute(
        'INSERT INTO orders (customer_id, sku, qty, net_cents, discount_cents, total_cents, needs_approval, created)'
        ' VALUES (?, ?, ?, ?, ?, ?, ?, ?)',
        (customer['id'], sku, qty, net, discount, total, int(needs_approval), today))
    conn.execute('UPDATE items SET stock = stock - ? WHERE sku = ?', (qty, sku))
    conn.execute('UPDATE customers SET last_order = ? WHERE id = ?', (today, customer['id']))
    conn.commit()
    conn.close()
    return {
        'id': cursor.lastrowid,
        'net_cents': net,
        'discount_cents': discount,
        'total_cents': total,
        'needs_approval': needs_approval,
    }
