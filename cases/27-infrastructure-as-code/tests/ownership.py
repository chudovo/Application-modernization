"""Does the configuration own the environment, or did it only create it once?

The contract (tests/contract.py) asks what the environment does today. These tests ask what happens
next: a second plan, a change someone types on the server, a container that gets another address,
a plan that would delete the data. They run against an environment that Terraform has applied.

    TARGET=after python3 tests/ownership.py
    TARGET=first-port python3 tests/expect.py ownership 02 04 05 06 07
"""
import os
import subprocess
import time
import unittest
import urllib.error
import urllib.request

TARGET = os.environ.get('TARGET', 'after')
CASE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
URL = 'http://127.0.0.1:%s' % os.environ.get('SHOP_PORT', '8080')
PASSWORDS = [os.environ.get('SHOP_SUPER_PASSWORD', 'super-Zk4-secret'),
             os.environ.get('SHOP_APP_PASSWORD', 'app-Qm7-secret'),
             os.environ.get('SHOP_REPORT_PASSWORD', 'report-Lx2-secret')]

NO_CHANGES, CHANGES = 0, 2   # exit codes of "terraform plan -detailed-exitcode"


def terraform(*arguments):
    result = subprocess.run((os.path.join(CASE, 'scripts', 'tf.sh'), TARGET) + arguments + ('-no-color',),
                            capture_output=True, text=True, timeout=600)
    return result.returncode, result.stdout + result.stderr


def plan():
    return terraform('plan', '-detailed-exitcode')


def apply(*arguments):
    code, output = terraform('apply', '-auto-approve', *arguments)
    assert code == 0, output[-2000:]


def docker(*arguments):
    return subprocess.run(('docker',) + arguments, capture_output=True, text=True, timeout=120)


def psql(database, statement):
    result = docker('exec', 'shop-db', 'psql', '-X', '-tA', '-v', 'ON_ERROR_STOP=1', '-U', 'postgres', '-d', database, '-c', statement)
    assert result.returncode == 0, result.stderr
    return result.stdout.strip()


def status(path):
    try:
        with urllib.request.urlopen(URL + path, timeout=5) as response:
            return response.status
    except urllib.error.HTTPError as error:
        return error.code
    except OSError:
        return 0


def answers(path, seconds):
    deadline = time.time() + seconds
    while time.time() < deadline:
        if status(path) == 200:
            return True
        time.sleep(0.5)
    return False


class Ownership(unittest.TestCase):

    def setUp(self):
        self.assertTrue(answers('/orders', 60), 'the environment is not up')

    def test_01_a_second_plan_has_nothing_to_do(self):
        code, output = plan()
        self.assertEqual(NO_CHANGES, code, output[-1500:])

    def test_02_the_state_file_holds_no_password(self):
        with open(os.path.join(CASE, TARGET, 'terraform.tfstate')) as state:
            text = state.read()
        self.assertEqual([], [number for number, password in enumerate(PASSWORDS, 1) if password in text],
                         'passwords found in terraform.tfstate (1 superuser, 2 application, 3 reporting)')

    def test_03_a_container_setting_changed_by_hand_shows_in_the_next_plan(self):
        # Somebody raises the memory limit during an incident and means to put it back.
        self.assertEqual(0, docker('update', '--memory', '512m', '--memory-swap', '512m', 'shop-app').returncode)
        try:
            code, output = plan()
            self.assertEqual(CHANGES, code, output[-1500:])
            self.assertIn('docker_container.app', output)
        finally:
            apply()

    def test_04_a_grant_typed_into_psql_shows_in_the_next_plan(self):
        # "Just for this one correction": the reporting login may write again.
        psql('shop', 'GRANT INSERT, UPDATE ON orders TO shop_report')
        try:
            code, output = plan()
            self.assertEqual(CHANGES, code, 'the plan says: no changes')
            apply()
            self.assertEqual('f', psql('shop', "SELECT has_table_privilege('shop_report', 'orders', 'UPDATE')"))
        finally:
            psql('shop', 'REVOKE INSERT, UPDATE ON orders FROM shop_report')

    def test_05_a_dropped_extension_is_put_back_by_the_next_apply(self):
        self.assertEqual(200, status('/orders?search=Mueller'))
        psql('shop', 'DROP EXTENSION pg_trgm')
        try:
            self.assertEqual(500, status('/orders?search=Mueller'))
            apply()
            self.assertEqual(200, status('/orders?search=Mueller'), 'search still fails after terraform apply')
        finally:
            psql('shop', 'CREATE EXTENSION IF NOT EXISTS pg_trgm')

    def test_06_the_site_answers_after_the_application_got_another_address(self):
        # The application container is gone and, before it is started again, another container
        # takes its address in the network. This is the 502 of January 2023.
        self.assertEqual(0, docker('rm', '-f', 'shop-app').returncode)
        self.assertEqual(0, docker('run', '-d', '--name', 'shop-squatter', '--network', 'shop', 'nginx:1.29').returncode)
        try:
            apply()
            self.assertTrue(answers('/orders', 20), 'status %d twenty seconds after terraform apply' % status('/orders'))
        finally:
            docker('rm', '-f', 'shop-squatter')
            if not answers('/orders', 1):
                docker('restart', 'shop-proxy')

    def test_07_no_plan_can_delete_the_volume_with_the_orders(self):
        code, output = terraform('plan', '-destroy')
        self.assertNotEqual(0, code, 'terraform plan -destroy succeeded; it lists: ' +
                            ', '.join(line.strip() for line in output.splitlines() if 'will be destroyed' in line))
        self.assertIn('prevent_destroy', output)

    def test_08_known_gap_a_file_edited_inside_a_container_is_not_seen(self):
        # Not a feature. The provider writes the uploaded file when it creates the container and never
        # reads it back, so this change stays invisible until the container is replaced. The test is here
        # so that the README cannot claim more than what happens.
        edit = "sed -i 's/proxy_set_header Host/proxy_set_header X-Edited-By-Hand 1; proxy_set_header Host/' /etc/nginx/conf.d/default.conf"
        self.assertEqual(0, docker('exec', 'shop-proxy', 'sh', '-c', edit + ' && nginx -s reload').returncode)
        try:
            code, output = plan()
            self.assertEqual(NO_CHANGES, code, output[-1500:])
        finally:
            apply('-replace=docker_container.proxy')


if __name__ == '__main__':
    unittest.main(verbosity=2)
