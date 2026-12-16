"""Stockroom: the back office of a small warehouse. Python 3, standard library only."""
import os
import sys
from wsgiref.simple_server import WSGIRequestHandler, make_server

from stockroom.web import application


class QuietHandler(WSGIRequestHandler):
    def log_message(self, format, *args):
        pass


if __name__ == '__main__':
    port = int(os.environ.get('PORT', '8000'))
    print(f'stockroom on Python {sys.version.split()[0]}, port {port}', file=sys.stderr)
    make_server('0.0.0.0', port, application, handler_class=QuietHandler).serve_forever()
