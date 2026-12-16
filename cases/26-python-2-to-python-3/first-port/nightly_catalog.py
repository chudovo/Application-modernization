# -*- coding: utf-8 -*-
"""Nightly job: prints the catalogue for the web shop. The upload that follows compares
the checksum with the one of the night before and skips the transfer when nothing changed."""
from stockroom import db

SHELF_TAGS = {'A': ['metal', 'small'], 'B': ['plastic', 'small'], 'C': ['cable', 'bulky'], 'D': ['metal']}

conn = db.connect()
for row in conn.execute('SELECT * FROM items ORDER BY sku'):
    own = [_f for _f in row['tags'].split(',') if _f]
    tags = set(own + SHELF_TAGS.get(row['sku'][0], []))
    print('%s;%s;%s' % (row['sku'], row['name'], ','.join(tags)))
conn.close()
