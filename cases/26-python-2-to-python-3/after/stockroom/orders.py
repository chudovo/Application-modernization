import datetime

from . import db, legacy
from .errors import Conflict, Refusal, whole_number


def create(customer_id: str, sku: str, qty_text: str, discount_text: str) -> dict:
    qty = whole_number(qty_text, 'Quantity')
    percent = whole_number(discount_text, 'Discount')
    if qty < 1:
        raise Refusal('Quantity must be at least 1')
    if percent < 0 or percent > 50:
        raise Refusal('Discount must be between 0 and 50')

    with db.connection() as conn:
        customer = conn.execute('SELECT * FROM customers WHERE id = ?', (customer_id,)).fetchone()
        item = conn.execute('SELECT * FROM items WHERE sku = ?', (sku,)).fetchone()
        if customer is None or item is None:
            raise Refusal('Unknown customer or item')
        if qty > item['stock']:
            raise Conflict(f"Not enough stock, {item['stock']} left")

        net = qty * item['price_cents']
        discount = legacy.discount_cents(net, percent)
        total = net - discount
        # an order above the credit limit waits for the sales manager
        needs_approval = legacy.above_limit(total, customer['credit_limit_cents'])

        today = datetime.date.today().isoformat()
        cursor = conn.execute(
            'INSERT INTO orders (customer_id, sku, qty, net_cents, discount_cents, total_cents, needs_approval, created)'
            ' VALUES (?, ?, ?, ?, ?, ?, ?, ?)',
            (customer['id'], sku, qty, net, discount, total, int(needs_approval), today))
        conn.execute('UPDATE items SET stock = stock - ? WHERE sku = ?', (qty, sku))
        conn.execute('UPDATE customers SET last_order = ? WHERE id = ?', (today, customer['id']))
    return {
        'id': cursor.lastrowid,
        'net_cents': net,
        'discount_cents': discount,
        'total_cents': total,
        'needs_approval': needs_approval,
    }
