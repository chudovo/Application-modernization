#!/usr/bin/env python3
"""Reads the surefire report of the last run and compares the failed checks with the expected ones.
   expect-failed.py c04 c07 ...   exits 0 only if exactly these checks failed."""
import glob
import sys
import xml.etree.ElementTree as ET

expected = set(sys.argv[1:])
failed, total = set(), 0
for report in glob.glob("contract/target/surefire-reports/TEST-*.xml"):
    for case in ET.parse(report).getroot().iter("testcase"):
        total += 1
        if case.find("failure") is not None or case.find("error") is not None:
            failed.add(case.get("name").split("_")[0])
            message = (case.find("failure") if case.find("failure") is not None else case.find("error")).get("message", "")
            print(f"  {case.get('name')}: {message[:160]}")
print(f"passed {total - len(failed)} of {total}; failed: {' '.join(sorted(failed)) or 'none'}")
if failed != expected:
    print(f"expected to fail: {' '.join(sorted(expected)) or 'none'}")
    sys.exit(1)
