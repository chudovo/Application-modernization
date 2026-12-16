"""The inherited rules, without a server and without a database."""
import os
import sys
import unittest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', '..', 'after'))

from stockroom import legacy  # noqa: E402
from stockroom.errors import Refusal, whole_number  # noqa: E402


class Legacy(unittest.TestCase):

    def test_matchcode_changes_a_to_z_and_nothing_else(self):
        self.assertEqual('MüLLER GMBH', legacy.matchcode('Müller GmbH'))
        self.assertEqual('WEIß & GROß', legacy.matchcode(' Weiß & Groß '))
        self.assertEqual('ÖSTERLE', legacy.matchcode('Österle'))
        self.assertNotEqual('Müller GmbH'.upper(), legacy.matchcode('Müller GmbH'))

    def test_names_sort_by_bytes_after_folding_a_to_z(self):
        names = ['äpfel & mehr', 'Zeller', 'Ärztehaus Nord', 'meyer', 'Müller']
        self.assertEqual(['meyer', 'Müller', 'Zeller', 'Ärztehaus Nord', 'äpfel & mehr'],
                         sorted(names, key=legacy.name_sort_key))

    def test_length_is_counted_in_bytes(self):
        self.assertEqual((4, 5), (len('Köln'), legacy.byte_length('Köln')))
        self.assertEqual(33, legacy.byte_length('Bürogemeinschaft Köln-Süd GbR.'))

    def test_a_field_is_padded_to_a_width_in_bytes(self):
        self.assertEqual(b'K\xc3\xb6ln     ', legacy.field('Köln', 10))
        self.assertEqual(10, len(legacy.field('Gießen', 10)))

    def test_half_a_cent_of_discount_goes_up(self):
        self.assertEqual([13, 38, 63, 88], [legacy.discount_cents(net, 5) for net in (250, 750, 1250, 1750)])
        self.assertEqual([12, 38, 62, 88], [round(net * 5 / 100.0) for net in (250, 750, 1250, 1750)])

    def test_value_text(self):
        self.assertEqual(['0.0', '33.0', '3.3', '90.93', '0.07', '250.0'],
                         [legacy.value_text(stock, price) for stock, price in
                          ((0, 110), (30, 110), (3, 110), (7, 1299), (7, 1), (100, 250))])

    def test_a_missing_date_sorts_first(self):
        dates = ['2026-12-01', None, '2026-11-20', None]
        self.assertEqual([None, None, '2026-11-20', '2026-12-01'], sorted(dates, key=legacy.never_ordered_first))

    def test_no_credit_limit_means_approval(self):
        self.assertEqual([True, True, False, False],
                         [legacy.above_limit(*case) for case in ((1, None), (501, 500), (500, 500), (0, 0))])

    def test_whole_number(self):
        self.assertEqual(12, whole_number('12', 'Quantity'))
        with self.assertRaises(Refusal) as refused:
            whole_number('five', 'Quantity')
        self.assertEqual('Quantity must be a whole number', refused.exception.message)


if __name__ == '__main__':
    unittest.main(verbosity=2)
