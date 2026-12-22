#!/usr/bin/env python3
"""Green only if the last contract run failed exactly the checks given: expect-failed.py c16 c17 ..."""
import json, sys
result = json.load(open("contract/result.json"))
expected, failed = sorted(sys.argv[1:]), result["failed"]
print(f"checks run: {result['run']}, passed: {result['run'] - len(failed)}, failed: {' '.join(failed) or 'none'}")
if failed != expected:
    sys.exit(f"expected to fail: {' '.join(expected) or 'none'}")
