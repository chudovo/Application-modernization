"""What the tests share: where each version listens, how its data is reset, one HTTP call."""
import json
import os
import shutil
import subprocess
import unittest
import urllib.error
import urllib.parse
import urllib.request

CASE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DATA = os.path.join(CASE, '.data')
PORTS = {'before': 8101, 'first-port': 8102, 'after': 8103}


class Response:
    def __init__(self, status, headers, body):
        self.status, self.headers, self.body = status, headers, body

    @property
    def text(self):
        return self.body.decode('utf-8')

    @property
    def json(self):
        return json.loads(self.body)


class Target:
    def __init__(self, name):
        self.name = name
        self.base = 'http://localhost:%d' % PORTS[name]
        self.data = os.path.join(DATA, name)

    def reset(self):
        """The state the old system left behind: database, pickle files, goods received file."""
        self.adopt(os.path.join(DATA, 'seed'))

    def adopt(self, source):
        """Replaces the data of this version with a copy of another directory."""
        for name in os.listdir(self.data):
            path = os.path.join(self.data, name)
            shutil.rmtree(path) if os.path.isdir(path) else os.remove(path)
        shutil.copytree(source, self.data, dirs_exist_ok=True)

    def call(self, method, path, form=None, json_body=None):
        data = None
        headers = {'Connection': 'close'}
        if form is not None:
            data = urllib.parse.urlencode(form).encode('ascii')
            headers['Content-Type'] = 'application/x-www-form-urlencoded'
        if json_body is not None:
            data = json.dumps(json_body).encode('ascii')
            headers['Content-Type'] = 'application/json'
        request = urllib.request.Request(self.base + path, data=data, method=method, headers=headers)
        try:
            with urllib.request.urlopen(request, timeout=20) as answer:
                return Response(answer.status, answer.headers, answer.read())
        except urllib.error.HTTPError as error:
            return Response(error.code, error.headers, error.read())

    def get(self, path):
        return self.call('GET', path)

    def post(self, path, **form):
        return self.call('POST', path, form=form)

    def run(self, *command):
        """Runs a command inside the container of this version, the way cron would."""
        done = subprocess.run(['docker', 'compose', 'exec', '-T', self.name] + list(command),
                              cwd=CASE, capture_output=True, timeout=60)
        return done.returncode, done.stdout, done.stderr


def q(text):
    return urllib.parse.quote(text)


class Scenario(unittest.TestCase):
    """Every scenario starts from the seed and talks to the version named in TARGET."""
    maxDiff = None

    def setUp(self):
        self.app = Target(os.environ.get('TARGET', 'before'))
        self.app.reset()
