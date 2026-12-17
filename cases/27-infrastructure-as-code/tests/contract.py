"""What the environment has to do, whoever built it.

Thirteen checks, written by looking at the server that runs today, not at the wiki page that
describes it. They run from outside: HTTP through the proxy, SQL as the logins the people use,
and questions to Docker about the containers. They do not know how the environment was made.

    python3 tests/contract.py            # against the environment named "shop" on port 8080
    SHOP_NAME=staging SHOP_PORT=8081 SHOP_DB_PORT=5433 python3 tests/contract.py
"""
import json
import os
import socket
import subprocess
import time
import unittest
import urllib.error
import urllib.request

NAME = os.environ.get('SHOP_NAME', 'shop')
URL = 'http://127.0.0.1:%s' % os.environ.get('SHOP_PORT', '8080')
DB_PORT = int(os.environ.get('SHOP_DB_PORT', '5432'))
APP_PASSWORD = os.environ.get('SHOP_APP_PASSWORD', 'app-Qm7-secret')
REPORT_PASSWORD = os.environ.get('SHOP_REPORT_PASSWORD', 'report-Lx2-secret')


def call(method, path, body=None, content_type='application/json', timeout=30):
    request = urllib.request.Request(URL + path, data=body, method=method)
    if body is not None:
        request.add_header('Content-Type', content_type)
    try:
        with urllib.request.urlopen(request, timeout=timeout) as response:
            return response.status, response.read()
    except urllib.error.HTTPError as error:
        return error.code, error.read()


def docker(*arguments):
    return subprocess.run(('docker',) + arguments, capture_output=True, text=True, timeout=120)


def inspect(container, template):
    result = docker('inspect', '-f', template, '%s-%s' % (NAME, container))
    assert result.returncode == 0, result.stderr
    return result.stdout.strip()


def sql(role, password, statement):
    """Runs one statement the way a person with that login would: over the network, with the password."""
    result = docker('run', '--rm', '--network', NAME, 'postgres:17', 'psql', '-X', '-tA', '-v', 'ON_ERROR_STOP=1',
                    'postgresql://%s:%s@%s-db/shop' % (role, password, NAME), '-c', statement)
    return result.returncode, (result.stdout + result.stderr).strip()


def wait_until_up(seconds):
    deadline = time.time() + seconds
    while time.time() < deadline:
        try:
            # A short timeout: a request sent while the container is away can hang in the proxy.
            if call('GET', '/health', timeout=2)[0] == 200:
                return True
        except OSError:
            pass
        time.sleep(0.5)
    return False


def setUpModule():
    # An environment that was started a second ago gets a minute to come up. If it does not,
    # the checks run anyway and say what is missing.
    wait_until_up(60)


class Contract(unittest.TestCase):

    def test_01_the_list_of_orders_is_served_through_the_proxy(self):
        status, body = call('GET', '/orders')
        self.assertEqual(200, status)
        self.assertIsInstance(json.loads(body), list)

    def test_02_a_new_order_is_saved(self):
        status, body = call('POST', '/orders', json.dumps({'customer': 'Becker GmbH', 'total_cents': 12900}).encode())
        self.assertEqual(201, status)
        created = json.loads(body)['id']
        self.assertIn(created, [order['id'] for order in json.loads(call('GET', '/orders')[1])])

    def test_03_search_finds_a_customer_despite_a_typing_mistake(self):
        call('POST', '/orders', json.dumps({'customer': 'Mueller Maschinenbau', 'total_cents': 4500}).encode())
        status, body = call('GET', '/orders?search=Mueler%20Maschinenbau')
        self.assertEqual(200, status)
        self.assertIn('Mueller Maschinenbau', [order['customer'] for order in json.loads(body)])

    def test_04_a_scanned_delivery_note_of_5_mb_is_accepted(self):
        status, body = call('POST', '/orders/1/attachment', b'%PDF' + bytes(5 * 1024 * 1024), 'application/pdf')
        self.assertEqual(201, status)
        self.assertEqual(5 * 1024 * 1024 + 4, json.loads(body)['bytes'])

    def test_05_the_application_sees_the_address_of_the_client(self):
        status, body = call('GET', '/whoami')
        self.assertEqual(200, status)
        self.assertRegex(json.loads(body)['client'] or '', r'^\d+\.\d+\.\d+\.\d+$')

    def test_06_the_reporting_login_reads_the_orders(self):
        code, output = sql('shop_report', REPORT_PASSWORD, 'SELECT count(*) FROM orders')
        self.assertEqual(0, code, output)

    def test_07_the_reporting_login_cannot_change_an_order(self):
        code, output = sql('shop_report', REPORT_PASSWORD, 'UPDATE orders SET total_cents = 0 WHERE false')
        self.assertNotEqual(0, code, 'the UPDATE was accepted')
        self.assertIn('permission denied', output)

    def test_08_a_report_is_stopped_after_30_seconds(self):
        code, output = sql('shop_report', REPORT_PASSWORD, 'SHOW statement_timeout')
        self.assertEqual((0, '30s'), (code, output))

    def test_09_the_database_port_is_closed_to_other_machines(self):
        # The address under which this machine is reachable from the container network stands in
        # for "another machine in the office". The loopback address must still work for the administrator.
        gateway = inspect('db', '{{range .NetworkSettings.Networks}}{{.Gateway}}{{end}}')
        with socket.socket() as probe:
            probe.settimeout(3)
            self.assertNotEqual(0, probe.connect_ex((gateway, DB_PORT)), 'port %d answers on %s' % (DB_PORT, gateway))
        with socket.socket() as probe:
            probe.settimeout(3)
            self.assertEqual(0, probe.connect_ex(('127.0.0.1', DB_PORT)))

    def test_10_the_application_comes_back_after_a_crash(self):
        self.assertTrue(wait_until_up(30))
        pid = inspect('app', '{{.State.Pid}}')
        kill = ['kill', '-9', pid] if os.geteuid() == 0 else ['sudo', '-n', 'kill', '-9', pid]
        subprocess.run(kill, check=True)
        self.assertTrue(wait_until_up(30), 'the site is still down 30 seconds after the process died')

    def test_11_the_application_cannot_take_more_than_256_mb(self):
        self.assertEqual(str(256 * 1024 * 1024), inspect('app', '{{.HostConfig.Memory}}'))

    def test_12_the_application_log_cannot_fill_the_disk(self):
        self.assertEqual('10m 3', inspect('app', '{{index .HostConfig.LogConfig.Config "max-size"}} '
                                                 '{{index .HostConfig.LogConfig.Config "max-file"}}'))

    def test_13_the_day_of_a_report_is_the_day_in_berlin(self):
        code, output = sql('shop_report', REPORT_PASSWORD, 'SHOW timezone')
        self.assertEqual((0, 'Europe/Berlin'), (code, output))


if __name__ == '__main__':
    unittest.main(verbosity=2)
