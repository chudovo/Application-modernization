# -*- coding: utf-8 -*-
# Stockroom: the back office of a small warehouse. Python 2.7, standard library only.
import os
import sys
from wsgiref.simple_server import make_server, WSGIRequestHandler

from stockroom.app import application


class QuietHandler(WSGIRequestHandler):
    def log_message(self, format, *args):
        pass


if __name__ == '__main__':
    port = int(os.environ.get('PORT', '8000'))
    print('stockroom on Python %s, port %d' % (sys.version.split()[0], port), file=sys.stderr)
    make_server('0.0.0.0', port, application, handler_class=QuietHandler).serve_forever()
