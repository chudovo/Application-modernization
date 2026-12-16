"""The nightly catalogue job, run inside the container the way cron runs it: a new process every night.
The upload after it compares checksums, so the same data has to give the same bytes."""
import hashlib
import unittest

from support import Scenario


class Nightly(Scenario):

    def catalogue(self):
        code, out, err = self.app.run('python', 'nightly_catalog.py')
        self.assertEqual(0, code, err.decode('utf-8', 'replace'))
        return out

    def test_1_the_catalogue_lists_every_item_with_its_tags(self):
        lines = self.catalogue().decode('utf-8').splitlines()
        self.assertEqual(4, len(lines))
        sku, name, tags = lines[1].split(';')
        self.assertEqual(('B-200', 'Dübel 6 mm'), (sku, name))
        self.assertEqual({'indoor', 'nylon', 'metric', 'plastic', 'small'}, set(tags.split(',')))

    def test_2_five_nights_with_the_same_data_give_the_same_file(self):
        checksums = {hashlib.md5(self.catalogue()).hexdigest() for night in range(5)}
        print('RESULT nightly catalogue, %s: %d different files in 5 runs' % (self.app.name, len(checksums)))
        self.assertEqual(1, len(checksums))


if __name__ == '__main__':
    unittest.main(verbosity=2)
