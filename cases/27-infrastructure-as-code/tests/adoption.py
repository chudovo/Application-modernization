"""After scripts/adopt.sh: is this still the old server, and does Terraform now own all of it?

scripts/by-hand.sh builds the server, three orders are entered, scripts/adopt.sh runs, then these tests.
"""
import json
import os
import subprocess
import unittest
import urllib.request

CASE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
URL = 'http://127.0.0.1:%s' % os.environ.get('SHOP_PORT', '8080')


def run(*command):
    return subprocess.run(command, capture_output=True, text=True, timeout=600)


class Adoption(unittest.TestCase):

    def test_01_the_orders_entered_before_are_still_there(self):
        with urllib.request.urlopen(URL + '/orders', timeout=10) as response:
            customers = [order['customer'] for order in json.loads(response.read())]
        self.assertEqual(['Altbestand AG', 'Becker GmbH', 'Mueller Maschinenbau'], customers[:3])

    def test_02_the_volume_is_the_one_the_server_had(self):
        with open(os.path.join(CASE, 'after', 'volume-before.txt')) as before:
            self.assertEqual(before.read().strip(), run('docker', 'volume', 'inspect', '-f', '{{.CreatedAt}}', 'shop-pgdata').stdout.strip())

    def test_03_every_object_on_the_server_is_in_the_state(self):
        result = run(os.path.join(CASE, 'scripts', 'tf.sh'), 'after', 'state', 'list')
        self.assertEqual(0, result.returncode, result.stderr)
        self.assertEqual(13, len(result.stdout.split()), result.stdout)

    def test_04_the_next_plan_has_nothing_to_do(self):
        result = run(os.path.join(CASE, 'scripts', 'tf.sh'), 'after', 'plan', '-detailed-exitcode', '-no-color')
        self.assertEqual(0, result.returncode, result.stdout[-1500:])

    def test_05_the_setting_typed_into_the_database_in_2025_is_still_in_the_volume(self):
        # Nothing in after/ sets the time zone on the database; main.tf sets it on the server. The old
        # setting came along inside the volume. It is harmless and it is the one thing Terraform does not see.
        result = run('docker', 'exec', 'shop-db', 'psql', '-X', '-tA', '-U', 'postgres', '-c',
                     "SELECT array_to_string(setconfig, ',') FROM pg_db_role_setting s JOIN pg_database d ON d.oid = s.setdatabase WHERE d.datname = 'shop' AND s.setrole = 0")
        self.assertEqual('TimeZone=Europe/Berlin', result.stdout.strip())


if __name__ == '__main__':
    unittest.main(verbosity=2)
