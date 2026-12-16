"""Nightly job: prints the catalogue for the web shop. The upload that follows compares
the checksum with the one of the night before and skips the transfer when nothing changed."""
import sys

from stockroom import db

SHELF_TAGS = {'A': ['metal', 'small'], 'B': ['plastic', 'small'], 'C': ['cable', 'bulky'], 'D': ['metal']}

sys.stdout.reconfigure(encoding='utf-8')
with db.connection() as conn:
    for row in conn.execute('SELECT * FROM items ORDER BY sku'):
        own = [tag for tag in row['tags'].split(',') if tag]
        # A set has no order. Python 2 returned the same one every night; Python 3 picks a new
        # one for every process. Sorted, the output only changes when the data does.
        tags = sorted(set(own + SHELF_TAGS.get(row['sku'][0], [])))
        print(f"{row['sku']};{row['name']};{','.join(tags)}")
