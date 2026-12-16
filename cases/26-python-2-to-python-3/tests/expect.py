"""Runs a test module that is expected to fail and checks that it fails the way the README says.

    TARGET=first-port python expect.py test_contract 02 04 05     exactly these scenarios fail
    TARGET=first-port python expect.py test_nightly all            every test fails

Exit code 0 only if the list of failed tests is the expected one. The build uses this to keep
the numbers in the README true: if the first port starts passing a scenario, the build turns red.
"""
import re
import sys
import unittest

module, expected = sys.argv[1], sys.argv[2:]
suite = unittest.defaultTestLoader.loadTestsFromName(module)
total = suite.countTestCases()
result = unittest.TextTestRunner(verbosity=2).run(suite)


def number(test):
    return re.match(r'test_(\d+)', test.id().split('.')[-1]).group(1)


failed = sorted(number(test) for test, _ in result.failures + result.errors)
if expected == ['all']:
    expected = sorted(number(test) for group in suite for test in group)
print('RESULT %s: %d of %d passed; failed: %s' % (module, total - len(failed), total, ' '.join(failed) or 'none'))
if failed != sorted(expected):
    print('EXPECTED to fail: %s' % ' '.join(sorted(expected)))
    sys.exit(1)
