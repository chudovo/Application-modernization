"""Goods put aside for a customer who has not ordered yet. One pickle file per hold.

Step 1 of the move keeps the files exactly as Python 2 wrote them, so that the old application
can open what this one saves and the other way round. That means protocol 2 and byte strings.
The files are read with encoding='bytes' and decoded here, as UTF-8, which is what they contain.
"""
import datetime
import os
import pickle

from . import db
from .errors import NotFound, Refusal, whole_number

PROTOCOL = 2    # the newest protocol Python 2.7 reads; the default of Python 3 is 5


def _file(number: int) -> str:
    return db.path('holds', f'{number}.pickle')


def create(customer_id: str, sku: str, qty_text: str) -> dict:
    qty = whole_number(qty_text, 'Quantity')
    with db.connection() as conn:
        customer = conn.execute('SELECT * FROM customers WHERE id = ?', (customer_id,)).fetchone()
    if customer is None:
        raise Refusal('Unknown customer')
    hold = {
        b'customer': customer['name'].encode('utf-8'),
        b'created': datetime.datetime.now().replace(microsecond=0),
        b'lines': [(sku.encode('utf-8'), qty)],
    }
    numbers = [int(name.split('.')[0]) for name in os.listdir(db.path('holds'))]
    number = max(numbers, default=0) + 1
    with open(_file(number), 'wb') as f:
        pickle.dump(hold, f, PROTOCOL)
    return {'id': number}


def load(number_text: str) -> dict:
    number = whole_number(number_text, 'Hold')
    if not os.path.exists(_file(number)):
        raise NotFound('No such hold')
    with open(_file(number), 'rb') as f:
        hold = pickle.load(f, encoding='bytes')
    return {
        'id': number,
        'customer': hold[b'customer'].decode('utf-8'),
        'created': hold[b'created'].isoformat(),
        'lines': [{'sku': sku.decode('utf-8'), 'qty': qty} for sku, qty in hold[b'lines']],
    }
