"""Twenty-six scenarios over HTTP. The old application on Python 2.7 decides what is expected:
every one of them passed against it before anything else was written."""
import datetime
import unittest

from support import Scenario, q

MEYER, MUELLER, NORDWIND, STRASSENBAU = 1, 2, 3, 4


class Contract(Scenario):

    # ---- items -------------------------------------------------------------------------

    def test_01_items_are_listed_in_the_order_of_their_number(self):
        answer = self.app.get('/items')
        self.assertEqual(200, answer.status)
        self.assertEqual(['A-100', 'B-200', 'C-300', 'D-400'], [item['sku'] for item in answer.json])
        self.assertEqual('Dübel 6 mm', answer.json[1]['name'])

    def test_02_an_item_shows_full_boxes_and_loose_pieces(self):
        item = self.app.get('/items/A-100').json       # 30 on the shelf, 12 to a box
        self.assertEqual('2 boxes and 6 loose', '%s boxes and %s loose' % (item['boxes'], item['loose']))

    # ---- customers ---------------------------------------------------------------------

    def test_03_a_new_customer_gets_a_matchcode(self):
        answer = self.app.post('/customers', name='Hansen & Co', city='Bremen', credit_limit='30000')
        self.assertEqual(201, answer.status)
        self.assertEqual('HANSEN & CO', answer.json['matchcode'])
        self.assertEqual(30000, answer.json['credit_limit_cents'])

    def test_04_the_matchcode_of_a_name_with_umlauts_is_built_as_before(self):
        # The matchcode is printed on delivery notes and typed into the accounting system.
        first = self.app.post('/customers', name='Bäckerei Österle', city='Ulm').json
        second = self.app.post('/customers', name='Weiß & Groß', city='Köln').json
        self.assertEqual(['BäCKEREI ÖSTERLE', 'WEIß & GROß'], [first['matchcode'], second['matchcode']])

    def test_05_search_finds_an_old_customer_with_an_umlaut(self):
        found = self.app.get('/customers?q=' + q('mül')).json
        self.assertEqual(['Müller GmbH'], [customer['name'] for customer in found])

    def test_06_search_finds_an_old_customer_without_an_umlaut(self):
        found = self.app.get('/customers?q=mey').json
        self.assertEqual(['Meyer AG'], [customer['name'] for customer in found])

    def test_07_a_name_that_does_not_fit_the_export_field_is_refused(self):
        # 30 characters, 33 bytes in UTF-8; the field in export/customers.txt is 30 bytes wide
        answer = self.app.post('/customers', name='Bürogemeinschaft Köln-Süd GbR.', city='Köln')
        self.assertEqual(400, answer.status)
        self.assertEqual('Name is too long, 30 characters at most', answer.json['error'])
        self.assertEqual(4, len(self.app.get('/customers').json))

    def test_08_customers_are_listed_by_name(self):
        names = [customer['name'] for customer in self.app.get('/customers').json]
        self.assertEqual(['Meyer AG', 'Müller GmbH', 'Nordwind KG', 'Straßenbau Weiß'], names)

    def test_09_sorted_by_last_order_the_customers_who_never_ordered_come_first(self):
        answer = self.app.get('/customers?sort=last_order')
        self.assertEqual(200, answer.status)
        self.assertEqual([None, None, '2026-11-20', '2026-12-01'],
                         [customer['last_order'] for customer in answer.json])

    # ---- orders ------------------------------------------------------------------------

    def test_10_an_order_without_a_discount(self):
        answer = self.app.post('/orders', customer=MEYER, sku='A-100', qty='5')
        self.assertEqual(201, answer.status)
        self.assertEqual({'id': 1, 'net_cents': 550, 'discount_cents': 0, 'total_cents': 550,
                          'needs_approval': False}, answer.json)

    def test_11_an_order_takes_the_goods_from_stock_and_dates_the_customer(self):
        self.app.post('/orders', customer=MEYER, sku='A-100', qty='5')
        self.assertEqual(25, self.app.get('/items/A-100').json['stock'])
        meyer = self.app.get('/customers?q=meyer').json[0]
        self.assertEqual(datetime.date.today().isoformat(), meyer['last_order'])

    def test_12_five_percent_discount_on_2_50_is_13_cents(self):
        answer = self.app.post('/orders', customer=MEYER, sku='B-200', qty='1', discount='5')
        self.assertEqual((13, 237), (answer.json['discount_cents'], answer.json['total_cents']))

    def test_13_ten_percent_discount_on_7_50_is_75_cents(self):
        answer = self.app.post('/orders', customer=MEYER, sku='B-200', qty='3', discount='10')
        self.assertEqual((75, 675), (answer.json['discount_cents'], answer.json['total_cents']))

    def test_14_a_quantity_that_is_not_a_number_is_refused_with_a_message(self):
        answer = self.app.post('/orders', customer=MEYER, sku='A-100', qty='five')
        self.assertEqual(400, answer.status)
        self.assertEqual('Quantity must be a whole number', answer.json['error'])

    def test_15_more_than_the_stock_is_refused_with_a_message(self):
        answer = self.app.post('/orders', customer=MEYER, sku='C-300', qty='8')
        self.assertEqual(409, answer.status)
        self.assertEqual('Not enough stock, 7 left', answer.json['error'])

    def test_16_an_order_above_the_credit_limit_waits_for_approval(self):
        above = self.app.post('/orders', customer=STRASSENBAU, sku='C-300', qty='5').json   # 64.95, limit 50.00
        below = self.app.post('/orders', customer=STRASSENBAU, sku='C-300', qty='1').json
        self.assertEqual([True, False], [above['needs_approval'], below['needs_approval']])

    def test_17_an_order_of_a_customer_without_a_credit_limit_waits_for_approval(self):
        answer = self.app.post('/orders', customer=NORDWIND, sku='A-100', qty='1')
        self.assertEqual(201, answer.status)
        self.assertEqual(True, answer.json['needs_approval'])

    # ---- files other systems read ------------------------------------------------------

    def test_18_the_stock_file_has_one_row_per_item(self):
        answer = self.app.get('/export/stock.csv')
        self.assertEqual(200, answer.status)
        self.assertEqual(5, len(answer.text.splitlines()))
        self.assertIn('Dübel 6 mm', answer.text)

    def test_19_the_stock_file_keeps_its_columns_in_the_old_order(self):
        # the accounting import takes the columns by position
        header = self.app.get('/export/stock.csv').text.splitlines()[0]
        self.assertEqual('sku,per_box,name,value,stock', header)

    def test_20_the_stock_file_writes_values_as_before(self):
        lines = self.app.get('/export/stock.csv').text.splitlines()
        header = lines[0].split(',')
        value = {line.split(',')[header.index('sku')]: line.split(',')[header.index('value')] for line in lines[1:]}
        self.assertEqual({'A-100': '33.0', 'B-200': '250.0', 'C-300': '90.93', 'D-400': '3.3'}, value)

    def test_21_the_customer_file_has_records_of_66_bytes(self):
        # the label printer cuts the file by position, in bytes
        body = self.app.get('/export/customers.txt').body
        self.assertEqual([66, 66, 66, 66], [len(record) for record in body.split(b'\n')[:-1]])
        self.assertTrue(body.endswith(b'0000005000\n'), body[-20:])

    def test_22_a_delivery_goes_to_stock(self):
        answer = self.app.call('POST', '/deliveries', json_body={'lines': [
            {'sku': 'A-100', 'qty': 24, 'note': ''}, {'sku': 'D-400', 'qty': 12, 'note': 'Ersatz für Rücksendung'}]})
        self.assertEqual((200, {'received': 36}), (answer.status, answer.json))
        self.assertEqual([54, 15], [self.app.get('/items/' + sku).json['stock'] for sku in ('A-100', 'D-400')])

    def test_23_a_delivery_is_written_to_the_goods_received_file(self):
        self.app.call('POST', '/deliveries', json_body={'lines': [
            {'sku': 'D-400', 'qty': 12, 'note': 'Ersatz für Rücksendung'}]})
        lines = self.app.get('/export/deliveries.csv').text.splitlines()
        self.assertEqual(['A-100,24,Nachlieferung für Köln', 'D-400,12,Ersatz für Rücksendung'], lines)

    def test_24_every_file_arrives_complete(self):
        self.app.call('POST', '/deliveries', json_body={'lines': [{'sku': 'D-400', 'qty': 1, 'note': 'Muster'}]})
        last_bytes = {name: self.app.get('/export/' + name).body[-7:]
                      for name in ('stock.csv', 'customers.txt', 'deliveries.csv')}
        self.assertEqual({'stock.csv': b',4.4,4\n', 'customers.txt': b'005000\n', 'deliveries.csv': b'Muster\n'}, last_bytes)

    # ---- goods put aside ---------------------------------------------------------------

    def test_25_goods_put_aside_can_be_read_back(self):
        created = self.app.post('/holds', customer=MEYER, sku='C-300', qty='2')
        self.assertEqual((201, {'id': 2}), (created.status, created.json))
        hold = self.app.get('/holds/2').json
        self.assertEqual(('Meyer AG', [{'sku': 'C-300', 'qty': 2}]), (hold['customer'], hold['lines']))

    def test_26_goods_put_aside_under_the_old_system_can_still_be_read(self):
        answer = self.app.get('/holds/1')
        self.assertEqual(200, answer.status)
        self.assertEqual({'id': 1, 'customer': 'Müller GmbH', 'created': '2026-12-01T09:30:00',
                          'lines': [{'sku': 'A-100', 'qty': 5}]}, answer.json)


if __name__ == '__main__':
    unittest.main(verbosity=2)
