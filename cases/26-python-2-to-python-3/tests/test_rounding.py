"""The rules in after/stockroom/legacy.py against tables printed by the interpreters themselves.

rounding-py27.txt and rounding-py3.txt are written by before/tools/rounding_table.py, the old
formulas, run on Python 2.7 and on Python 3 (see the workflow, or the README for the two commands).
"""
import os
import sys
import unittest

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, os.path.join(HERE, '..', 'after'))

from stockroom import legacy  # noqa: E402


def table(name):
    with open(os.path.join(HERE, name), encoding='ascii') as f:
        discounts, values = f.read().split('\n--\n')
    return discounts.split('\n'), values.rstrip('\n').split('\n')


class Rounding(unittest.TestCase):

    @classmethod
    def setUpClass(cls):
        cls.discounts27, cls.values27 = table('rounding-py27.txt')
        cls.discounts3, cls.values3 = table('rounding-py3.txt')
        cls.discount_cases = [(net, percent) for net in range(1, 10001) for percent in range(1, 51)]
        cls.value_cases = [(stock, price) for price in range(1, 2001) for stock in range(0, 301)]

    def test_1_the_discount_rule_equals_python_2_for_every_amount_in_the_table(self):
        self.assertEqual(len(self.discount_cases), len(self.discounts27))
        different = sum(1 for (net, percent), old in zip(self.discount_cases, self.discounts27)
                        if str(legacy.discount_cents(net, percent)) != old)
        print('RESULT discount: %d combinations, finished version differs from Python 2.7 in %d'
              % (len(self.discounts27), different))
        self.assertEqual(0, different)

    def test_2_the_old_formula_on_python_3_gives_other_discounts(self):
        pairs = list(zip(self.discount_cases, self.discounts27, self.discounts3))
        different = [(case, old, new) for case, old, new in pairs if old != new]
        lower = sum(1 for case, old, new in different if int(new) == int(old) - 1)
        print('RESULT discount: the old formula on Python 3 differs from Python 2.7 in %d of %d, %d of them one cent lower'
              % (len(different), len(pairs), lower))
        self.assertGreater(len(different), 0)
        self.assertEqual(len(different), lower)
        self.assertIn(((250, 5), '13', '12'), different)

    def test_3_the_value_text_equals_python_2_for_every_stock_and_price_in_the_table(self):
        self.assertEqual(len(self.value_cases), len(self.values27))
        different = sum(1 for (stock, price), old in zip(self.value_cases, self.values27)
                        if legacy.value_text(stock, price) != old)
        print('RESULT value: %d combinations, finished version differs from Python 2.7 in %d'
              % (len(self.values27), different))
        self.assertEqual(0, different)

    def test_4_the_old_formula_on_python_3_writes_other_values(self):
        different = [(old, new) for old, new in zip(self.values27, self.values3) if old != new]
        longest = max(len(new) for old, new in different)
        print('RESULT value: the old formula on Python 3 differs from Python 2.7 in %d of %d, the longest has %d characters'
              % (len(different), len(self.values27), longest))
        self.assertIn(('3.3', '3.3000000000000003'), different)


if __name__ == '__main__':
    unittest.main(verbosity=2)
