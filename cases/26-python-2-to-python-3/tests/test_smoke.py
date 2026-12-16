"""The walk a developer takes after a port: every page with data as it is typed in at a desk
(plain names, every field filled in), looking at the status of the answer.
All three versions pass it. That is the point: the first port passes it too."""
import unittest

from support import Scenario


class Smoke(Scenario):

    def test_every_page_answers(self):
        app = self.app
        self.assertEqual(200, app.get('/health').status)
        self.assertEqual(200, app.get('/items').status)
        self.assertEqual(200, app.get('/items/A-100').status)
        self.assertEqual(200, app.get('/customers').status)
        self.assertEqual(200, app.get('/customers?q=mey').status)
        customer = app.post('/customers', name='Test Customer', city='Testtown', credit_limit='10000')
        self.assertEqual(201, customer.status)
        self.assertEqual(201, app.post('/orders', customer=customer.json['id'], sku='A-100', qty='2', discount='10').status)
        self.assertEqual(200, app.call('POST', '/deliveries', json_body={'lines': [{'sku': 'A-100', 'qty': 5, 'note': 'test'}]}).status)
        hold = app.post('/holds', customer=customer.json['id'], sku='A-100', qty='1')
        self.assertEqual(201, hold.status)
        self.assertEqual(200, app.get('/holds/%d' % hold.json['id']).status)
        self.assertEqual(200, app.get('/holds/1').status)
        for name in ('stock.csv', 'customers.txt', 'deliveries.csv'):
            self.assertEqual(200, app.get('/export/' + name).status)


if __name__ == '__main__':
    unittest.main(verbosity=2)
