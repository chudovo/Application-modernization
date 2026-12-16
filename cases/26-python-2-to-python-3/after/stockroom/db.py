import os
import sqlite3
from contextlib import contextmanager

DATA = os.environ.get('STOCKROOM_DATA', 'data')


def path(*parts: str) -> str:
    return os.path.join(DATA, *parts)


@contextmanager
def connection():
    """One connection per request, committed on success. The text columns hold UTF-8,
    written by the old application as bytes, and arrive here as str."""
    conn = sqlite3.connect(path('stockroom.db'))
    conn.row_factory = sqlite3.Row
    try:
        yield conn
        conn.commit()
    finally:
        conn.close()
