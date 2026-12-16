# -*- coding: utf-8 -*-
import db

NAME_WIDTH = 30     # the width of the name field in export/customers.txt
CITY_WIDTH = 20


def matchcode(name):
    return name.strip().upper()


def describe(row):
    return {
        'id': row['id'],
        'name': row['name'],
        'matchcode': row['matchcode'],
        'city': row['city'],
        'credit_limit_cents': row['credit_limit_cents'],
        'last_order': row['last_order'],
    }


def create(name, city, credit_limit):
    name = name.strip()
    city = city.strip()
    if not name:
        raise ValueError, 'Name is required'
    if len(name) > NAME_WIDTH:
        raise ValueError, 'Name is too long, %d characters at most' % NAME_WIDTH
    if len(city) > CITY_WIDTH:
        raise ValueError, 'City is too long, %d characters at most' % CITY_WIDTH
    limit = None
    if credit_limit <> '':
        limit = long(credit_limit)
    conn = db.connect()
    cursor = conn.execute(
        'INSERT INTO customers (name, matchcode, city, credit_limit_cents) VALUES (?, ?, ?, ?)',
        (name, matchcode(name), city, limit))
    conn.commit()
    row = conn.execute('SELECT * FROM customers WHERE id = ?', (cursor.lastrowid,)).fetchone()
    conn.close()
    return describe(row)


def search(q, sort):
    conn = db.connect()
    if q:
        rows = conn.execute('SELECT * FROM customers WHERE matchcode LIKE ?', (matchcode(q) + '%',)).fetchall()
    else:
        rows = conn.execute('SELECT * FROM customers').fetchall()
    conn.close()
    found = map(describe, rows)
    if sort == 'last_order':
        # customers who never ordered come first: the sales office calls them from the top
        found.sort(key=lambda c: c['last_order'])
    else:
        found.sort(lambda a, b: cmp(a['name'].lower(), b['name'].lower()))
    return found
