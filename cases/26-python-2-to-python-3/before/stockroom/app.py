# -*- coding: utf-8 -*-
import json
import sys
import traceback
import urlparse

import customers
import exports
import holds
import items
import orders


class NotFound(Exception):
    pass


def first(form, name, default=''):
    if form.has_key(name):
        return form[name][0]
    return default


def as_json(status, data):
    return status, 'application/json', json.dumps(data, sort_keys=True)


def route(method, path, query, body):
    parts = filter(None, path.split('/'))
    if path == '/health':
        return '200 OK', 'text/plain', 'ok'

    if parts[:1] == ['items']:
        if len(parts) == 1:
            return as_json('200 OK', items.list_items())
        item = items.get_item(parts[1])
        if item is None:
            raise NotFound, 'No such item'
        return as_json('200 OK', item)

    if parts == ['customers']:
        if method == 'POST':
            form = urlparse.parse_qs(body)
            return as_json('201 Created', customers.create(
                first(form, 'name'), first(form, 'city'), first(form, 'credit_limit')))
        return as_json('200 OK', customers.search(first(query, 'q'), first(query, 'sort', 'name')))

    if parts == ['orders'] and method == 'POST':
        form = urlparse.parse_qs(body)
        return as_json('201 Created', orders.create(
            first(form, 'customer'), first(form, 'sku'), first(form, 'qty'), first(form, 'discount', '0')))

    if parts == ['deliveries'] and method == 'POST':
        return as_json('200 OK', exports.receive_delivery(json.loads(body)))

    if parts[:1] == ['holds']:
        if method == 'POST':
            form = urlparse.parse_qs(body)
            return as_json('201 Created', holds.create(
                first(form, 'customer'), first(form, 'sku'), first(form, 'qty')))
        hold = holds.load(parts[1])
        if hold is None:
            raise NotFound, 'No such hold'
        return as_json('200 OK', hold)

    if parts[:1] == ['export'] and len(parts) == 2:
        if parts[1] == 'stock.csv':
            return '200 OK', 'text/csv', exports.stock_csv()
        if parts[1] == 'customers.txt':
            return '200 OK', 'text/plain', exports.customers_fixed_width()
        if parts[1] == 'deliveries.csv':
            return '200 OK', 'text/csv', exports.deliveries_csv()

    raise NotFound, 'No such page'


def application(environ, start_response):
    method = environ['REQUEST_METHOD']
    path = environ.get('PATH_INFO', '/')
    query = urlparse.parse_qs(environ.get('QUERY_STRING', ''))
    length = int(environ.get('CONTENT_LENGTH') or 0)
    body = environ['wsgi.input'].read(length)
    try:
        status, content_type, out = route(method, path, query, body)
    except NotFound, e:
        status, content_type, out = as_json('404 Not Found', {'error': e.message})
    except orders.Conflict, e:
        status, content_type, out = as_json('409 Conflict', {'error': e.message})
    except ValueError, e:
        status, content_type, out = as_json('400 Bad Request', {'error': e.message})
    except Exception:
        print >>sys.stderr, 'ERROR %s %s' % (method, path)
        traceback.print_exc()
        status, content_type, out = '500 Internal Server Error', 'text/plain', ''
    start_response(status, [('Content-Type', content_type), ('Content-Length', str(len(out)))])
    return [out]
