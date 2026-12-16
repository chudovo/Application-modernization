# -*- coding: utf-8 -*-
import os
import sqlite3

DATA = os.environ.get('STOCKROOM_DATA', 'data')

SCHEMA = """
CREATE TABLE IF NOT EXISTS items (
    sku TEXT PRIMARY KEY,
    name TEXT NOT NULL,
    stock INTEGER NOT NULL,
    per_box INTEGER NOT NULL,
    price_cents INTEGER NOT NULL,
    tags TEXT NOT NULL DEFAULT ''
);
CREATE TABLE IF NOT EXISTS customers (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    name TEXT NOT NULL,
    matchcode TEXT NOT NULL,
    city TEXT NOT NULL DEFAULT '',
    credit_limit_cents INTEGER,
    last_order TEXT
);
CREATE TABLE IF NOT EXISTS orders (
    id INTEGER PRIMARY KEY AUTOINCREMENT,
    customer_id INTEGER NOT NULL,
    sku TEXT NOT NULL,
    qty INTEGER NOT NULL,
    net_cents INTEGER NOT NULL,
    discount_cents INTEGER NOT NULL,
    total_cents INTEGER NOT NULL,
    needs_approval INTEGER NOT NULL,
    created TEXT NOT NULL
);
"""


def path(name):
    return os.path.join(DATA, name)


def connect():
    conn = sqlite3.connect(path('stockroom.db'))
    # The forms deliver UTF-8 byte strings, and sqlite3 refuses those unless told otherwise.
    conn.text_factory = str
    conn.row_factory = sqlite3.Row
    return conn


def create_schema():
    if not os.path.isdir(DATA):
        os.makedirs(DATA, 0o755)
    if not os.path.isdir(path('holds')):
        os.makedirs(path('holds'), 0o755)
    conn = connect()
    conn.executescript(SCHEMA)
    conn.commit()
    conn.close()
