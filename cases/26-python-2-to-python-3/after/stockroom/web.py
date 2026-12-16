"""The only place where bytes become text and text becomes bytes.

Requests are decoded here, once. Handlers work with str and return str, or bytes for a file
whose layout is defined in bytes. Content-Length is taken from the bytes that are sent.
"""
import json
import sys
import traceback
from urllib.parse import parse_qs

from . import customers, exports, holds, items, orders
from .errors import NotFound, Refusal


def first(form: dict, name: str, default: str = '') -> str:
    return form[name][0] if name in form else default


def as_json(status: str, data) -> tuple[str, str, str]:
    return status, 'application/json', json.dumps(data, sort_keys=True)


def route(method: str, path: str, query: dict, body: bytes):
    parts = [part for part in path.split('/') if part]
    form = parse_qs(body.decode('utf-8')) if method == 'POST' and parts != ['deliveries'] else {}

    match method, parts:
        case 'GET', ['health']:
            return '200 OK', 'text/plain', 'ok'
        case 'GET', ['items']:
            return as_json('200 OK', items.list_items())
        case 'GET', ['items', sku]:
            return as_json('200 OK', items.get_item(sku))
        case 'GET', ['customers']:
            return as_json('200 OK', customers.search(first(query, 'q'), first(query, 'sort', 'name')))
        case 'POST', ['customers']:
            return as_json('201 Created', customers.create(
                first(form, 'name'), first(form, 'city'), first(form, 'credit_limit')))
        case 'POST', ['orders']:
            return as_json('201 Created', orders.create(
                first(form, 'customer'), first(form, 'sku'), first(form, 'qty'), first(form, 'discount', '0')))
        case 'POST', ['deliveries']:
            return as_json('200 OK', exports.receive_delivery(json.loads(body)))
        case 'POST', ['holds']:
            return as_json('201 Created', holds.create(
                first(form, 'customer'), first(form, 'sku'), first(form, 'qty')))
        case 'GET', ['holds', number]:
            return as_json('200 OK', holds.load(number))
        case 'GET', ['export', 'stock.csv']:
            return '200 OK', 'text/csv', exports.stock_csv()
        case 'GET', ['export', 'customers.txt']:
            return '200 OK', 'text/plain', exports.customers_fixed_width()
        case 'GET', ['export', 'deliveries.csv']:
            return '200 OK', 'text/csv', exports.deliveries_csv()
    raise NotFound('No such page')


def application(environ, start_response):
    method = environ['REQUEST_METHOD']
    path = environ.get('PATH_INFO', '/')
    query = parse_qs(environ.get('QUERY_STRING', ''))
    body = environ['wsgi.input'].read(int(environ.get('CONTENT_LENGTH') or 0))
    try:
        status, content_type, out = route(method, path, query, body)
    except Refusal as refusal:
        status, content_type, out = as_json(refusal.status, {'error': refusal.message})
    except Exception:
        print(f'ERROR {method} {path}', file=sys.stderr)
        traceback.print_exc()
        status, content_type, out = '500 Internal Server Error', 'text/plain', ''
    payload = out.encode('utf-8') if isinstance(out, str) else out
    start_response(status, [('Content-Type', content_type), ('Content-Length', str(len(payload)))])
    return [payload]
