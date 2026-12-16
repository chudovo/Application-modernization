# -*- coding: utf-8 -*-
"""Writes the data every version starts from. Run with Python 2.7 and the old application:
the database, the pickle files and the goods received file are what the old system left behind."""
import cPickle
import datetime
import os
import sys

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..'))

from stockroom import db, customers

db.create_schema()
conn = db.connect()
conn.executemany('INSERT INTO items VALUES (?, ?, ?, ?, ?, ?)', [
    ('A-100', 'Schraube M8', 30, 12, 110, 'outdoor,stainless,metric,din933'),
    ('B-200', 'Dübel 6 mm', 100, 50, 250, 'indoor,nylon,metric'),
    ('C-300', 'Kabel 5 m', 7, 1, 1299, 'indoor,copper,3x1.5,white,reel'),
    ('D-400', 'Öse 4 mm', 3, 10, 110, 'brass,metric,outdoor,marine'),
])
for name, city, limit, last_order in [
        ('Meyer AG', 'Hamburg', 100000, '2026-11-20'),
        ('Müller GmbH', 'Köln', 50000, '2026-12-01'),
        ('Nordwind KG', 'Kiel', None, None),
        ('Straßenbau Weiß', 'Gießen', 5000, None)]:
    conn.execute('INSERT INTO customers (name, matchcode, city, credit_limit_cents, last_order) VALUES (?, ?, ?, ?, ?)',
                 (name, customers.matchcode(name), city, limit, last_order))
conn.commit()
conn.close()

hold = {'customer': 'Müller GmbH', 'created': datetime.datetime(2026, 12, 1, 9, 30), 'lines': [('A-100', 5)]}
cPickle.dump(hold, open(db.path('holds/1.pickle'), 'wb'), cPickle.HIGHEST_PROTOCOL)

open(db.path('deliveries.csv'), 'wb').write('A-100,24,Nachlieferung für Köln\n')
print 'seed written to', db.DATA
