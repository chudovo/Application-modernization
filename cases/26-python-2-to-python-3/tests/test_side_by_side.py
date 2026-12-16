"""Step 1 of the move: the new version takes over the data directory of the old one, and the old
application has to be able to take it back. The tests hand the directory to and fro.
NEW names the version that plays the new one: 'after' (default) or 'first-port'."""
import os
import unittest

from support import Target, q


class SideBySide(unittest.TestCase):
    maxDiff = None

    def setUp(self):
        self.old = Target('before')
        self.new = Target(os.environ.get('NEW', 'after'))
        self.old.reset()
        self.new.reset()

    def hand_over(self, source, destination):
        destination.adopt(source.data)

    def test_1_a_customer_saved_by_the_new_version_is_found_by_the_old_one(self):
        created = self.new.post('/customers', name='Bäckerei Österle', city='Ulm', credit_limit='20000').json
        self.hand_over(self.new, self.old)
        found = self.old.get('/customers?q=' + q('bäck')).json
        self.assertEqual([created], found)

    def test_2_a_customer_saved_by_the_old_application_is_found_by_the_new_version(self):
        created = self.old.post('/customers', name='Weiß & Groß', city='Köln', credit_limit='20000').json
        self.hand_over(self.old, self.new)
        found = self.new.get('/customers?q=' + q('weiß')).json
        self.assertEqual([created], found)

    def test_3_goods_put_aside_by_the_new_version_can_be_opened_by_the_old_application(self):
        number = self.new.post('/holds', customer=2, sku='C-300', qty='2').json['id']
        expected = self.new.get('/holds/%d' % number).json
        self.hand_over(self.new, self.old)
        answer = self.old.get('/holds/%d' % number)
        self.assertEqual((200, expected), (answer.status, answer.json if answer.status == 200 else None))
        self.assertEqual('Müller GmbH', expected['customer'])

    def test_4_goods_put_aside_by_the_old_application_can_be_opened_by_the_new_version(self):
        number = self.old.post('/holds', customer=2, sku='C-300', qty='2').json['id']
        expected = self.old.get('/holds/%d' % number).json
        self.hand_over(self.old, self.new)
        self.assertEqual(expected, self.new.get('/holds/%d' % number).json)

    def test_5_the_files_for_other_systems_are_the_same_byte_for_byte(self):
        for app in (self.old, self.new):
            app.post('/customers', name='Bäckerei Österle', city='Ulm', credit_limit='20000')
            app.post('/orders', customer=1, sku='D-400', qty='2', discount='5')
            app.call('POST', '/deliveries', json_body={'lines': [{'sku': 'B-200', 'qty': 7, 'note': 'Größe geprüft'}]})
        for name in ('stock.csv', 'customers.txt', 'deliveries.csv'):
            self.assertEqual(self.old.get('/export/' + name).body, self.new.get('/export/' + name).body, name)

    def test_6_the_database_file_of_the_new_version_is_served_by_the_old_application(self):
        for name in ('äpfel & mehr', 'Zeller', 'Ärztehaus Nord', 'meyer & sohn'):
            self.new.post('/customers', name=name, city='Ulm')
        self.new.post('/orders', customer=3, sku='A-100', qty='6', discount='5')
        expected = [self.new.get(path).json for path in ('/items', '/customers', '/customers?sort=last_order')]
        self.hand_over(self.new, self.old)
        self.assertEqual(expected, [self.old.get(path).json for path in ('/items', '/customers', '/customers?sort=last_order')])


if __name__ == '__main__':
    unittest.main(verbosity=2)
