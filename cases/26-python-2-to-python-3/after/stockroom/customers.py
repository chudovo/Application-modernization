from . import db, legacy
from .errors import Refusal, whole_number

NAME_WIDTH = 30     # bytes: the width of the name field in export/customers.txt
CITY_WIDTH = 20


def describe(row) -> dict:
    return {
        'id': row['id'],
        'name': row['name'],
        'matchcode': row['matchcode'],
        'city': row['city'],
        'credit_limit_cents': row['credit_limit_cents'],
        'last_order': row['last_order'],
    }


def create(name: str, city: str, credit_limit: str) -> dict:
    name, city = name.strip(), city.strip()
    if not name:
        raise Refusal('Name is required')
    # The limit was always one of bytes; the message has said "characters" since 2011 and still does.
    if legacy.byte_length(name) > NAME_WIDTH:
        raise Refusal(f'Name is too long, {NAME_WIDTH} characters at most')
    if legacy.byte_length(city) > CITY_WIDTH:
        raise Refusal(f'City is too long, {CITY_WIDTH} characters at most')
    limit = whole_number(credit_limit, 'Credit limit') if credit_limit != '' else None
    with db.connection() as conn:
        cursor = conn.execute(
            'INSERT INTO customers (name, matchcode, city, credit_limit_cents) VALUES (?, ?, ?, ?)',
            (name, legacy.matchcode(name), city, limit))
        row = conn.execute('SELECT * FROM customers WHERE id = ?', (cursor.lastrowid,)).fetchone()
    return describe(row)


def search(q: str, sort: str) -> list[dict]:
    with db.connection() as conn:
        if q:
            rows = conn.execute('SELECT * FROM customers WHERE matchcode LIKE ?',
                                (legacy.matchcode(q) + '%',)).fetchall()
        else:
            rows = conn.execute('SELECT * FROM customers').fetchall()
    found = [describe(row) for row in rows]
    if sort == 'last_order':
        # customers who never ordered come first: the sales office calls them from the top
        found.sort(key=lambda c: legacy.never_ordered_first(c['last_order']))
    else:
        found.sort(key=lambda c: legacy.name_sort_key(c['name']))
    return found
