# -*- coding: utf-8 -*-
"""Goods put aside for a customer who has not ordered yet. One pickle file per hold."""
import pickle
import datetime
import os

from . import db


def create(customer_id, sku, qty):
    conn = db.connect()
    customer = conn.execute('SELECT * FROM customers WHERE id = ?', (customer_id,)).fetchone()
    conn.close()
    if customer is None:
        raise ValueError('Unknown customer')
    hold = {
        'customer': customer['name'],
        'created': datetime.datetime.now().replace(microsecond=0),
        'lines': [(sku, int(qty))],
    }
    numbers = [int(name.split('.')[0]) for name in os.listdir(db.path('holds'))]
    number = max(numbers + [0]) + 1
    f = open(db.path(os.path.join('holds', '%d.pickle' % number)), 'wb')
    pickle.dump(hold, f, pickle.HIGHEST_PROTOCOL)
    f.close()
    return {'id': number}


def load(number):
    path = db.path(os.path.join('holds', '%d.pickle' % int(number)))
    if not os.path.exists(path):
        return None
    hold = pickle.load(open(path, 'rb'), encoding='latin1')
    return {
        'id': int(number),
        'customer': hold['customer'],
        'created': hold['created'].isoformat(),
        'lines': [{'sku': sku, 'qty': qty} for sku, qty in hold['lines']],
    }
