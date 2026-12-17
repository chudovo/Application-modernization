"""Runs a test module that is expected to fail and checks that it fails the way the README says.

    python3 expect.py contract                                all thirteen checks pass
    python3 expect.py contract 04 09 10 11 12                 exactly these checks fail
    TARGET=first-port python3 expect.py ownership 02 04 05 06 07

Run it from the tests directory.

Exit code 0 only if the list of failed tests is the expected one. The build uses this to keep
the numbers in the README true: if the first port starts passing a check, the build turns red.
"""
import re
import sys
import unittest

module, expected = sys.argv[1], sys.argv[2:]


def number(test):
    return re.match(r'test_(\d+)', test.id().split('.')[-1]).group(1)


def tests_of(suite):
    for entry in suite:
        if isinstance(entry, unittest.TestSuite):
            yield from tests_of(entry)
        else:
            yield entry


suite = unittest.defaultTestLoader.loadTestsFromName(module)
total = suite.countTestCases()
if expected == ['all']:
    expected = [number(test) for test in tests_of(suite)]
result = unittest.TextTestRunner(verbosity=2).run(suite)
failed = sorted(number(test) for test, _ in result.failures + result.errors)
print('RESULT %s: %d of %d passed; failed: %s' % (module, total - len(failed), total, ' '.join(failed) or 'none'))
if failed != sorted(expected):
    print('EXPECTED to fail: %s' % ' '.join(sorted(expected)))
    sys.exit(1)
