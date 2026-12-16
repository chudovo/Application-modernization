"""What Python 2 did without being asked, written down as rules.

The old application never decided any of this. It followed from the interpreter: text was bytes,
round() went away from zero, str() of a float had twelve digits. Other systems and several years
of stored data now depend on the results, so the finished version keeps them, on purpose and in
one place. tests/unit and tests/test_rounding.py compare every function here with Python 2.7.
"""
import string

_ASCII_UPPER = str.maketrans(string.ascii_lowercase, string.ascii_uppercase)
_ASCII_LOWER = str.maketrans(string.ascii_uppercase, string.ascii_lowercase)


def matchcode(name: str) -> str:
    """The key printed on delivery notes and stored with every customer.

    Python 2 upper-cased a byte string, which changes a to z and nothing else:
    'Müller' became 'MüLLER', not 'MÜLLER', and 'Weiß' became 'WEIß', not 'WEISS'.
    """
    return name.strip(string.whitespace).translate(_ASCII_UPPER)


def name_sort_key(name: str) -> bytes:
    """The order of the customer list: a to z folded, everything else by its UTF-8 bytes."""
    return name.translate(_ASCII_LOWER).encode('utf-8')


def byte_length(text: str) -> int:
    """len() of the old application: the number of bytes in UTF-8. 'Köln' is 5."""
    return len(text.encode('utf-8'))


def field(text: str, width: int) -> bytes:
    """A field of a fixed-width record, padded with spaces to a width in bytes."""
    return text.encode('utf-8').ljust(width)


def discount_cents(net_cents: int, percent: int) -> int:
    """Half a cent goes up, as round() of Python 2 did. round() of Python 3 goes to the even cent."""
    return (net_cents * percent + 50) // 100


def value_text(stock: int, price_cents: int) -> str:
    """The value column of export/stock.csv as str() of a Python 2 float wrote it: 33.0, 3.3, 90.93."""
    whole, cents = divmod(stock * price_cents, 100)
    if cents % 10 == 0:
        return f'{whole}.{cents // 10}'
    return f'{whole}.{cents:02d}'


def never_ordered_first(last_order: str | None) -> tuple[bool, str]:
    """Sort key for a date that may be missing. Python 2 put None before every string."""
    return (last_order is not None, last_order or '')


def above_limit(total_cents: int, credit_limit_cents: int | None) -> bool:
    """Python 2 found every number greater than None, so an order of a customer without
    a credit limit always waited for approval. The sales office works with that."""
    return credit_limit_cents is None or total_cents > credit_limit_cents
