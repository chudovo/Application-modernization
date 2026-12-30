#!/usr/bin/env python3
"""Green only if the last run failed exactly the checks given: expect.py c04 c07 ..."""
import json, os, sys
result = json.load(open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "contract", "result.json")))
expected, failed = sorted(sys.argv[1:]), result["failed"]
print(f"{result['version']}: {result['checks'] - len(failed)} of {result['checks']} passed, failed: {' '.join(failed) or 'none'}")
if failed != expected:
    sys.exit(f"expected to fail: {' '.join(expected) or 'none'}")
