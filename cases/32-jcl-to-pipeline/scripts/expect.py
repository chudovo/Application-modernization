#!/usr/bin/env python3
"""Green only if the last contract run failed exactly the checks given: expect.py c07 c08 ..."""
import json, sys
result = json.load(open("contract/result.json"))
expected, failed = sorted(sys.argv[1:]), result["failed"]
print(f"{result['version']}: failed {' '.join(failed) or 'none'}")
if failed != expected:
    sys.exit(f"expected to fail: {' '.join(expected) or 'none'}")
