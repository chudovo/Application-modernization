"""Compares what two versions wrote for the same input, file by file and, for the master, account by account.

    python3 compare.py <directory of the old run> <directory of the new run>

Exit code 0 only if every file is the same, byte for byte.
"""
import json, os, sys
from decimal import Decimal
from host import Account

old, new = sys.argv[1], sys.argv[2]
read = lambda d, name: open(os.path.join(d, name), "rb").read() if os.path.exists(os.path.join(d, name)) else b""
report, same = {}, True
print(f"exit code: {open(os.path.join(old, 'RC')).read().strip()} and {open(os.path.join(new, 'RC')).read().strip()}")
for name, length in (("ACCTOUT", 80), ("GLOUT", 40), ("REJOUT", 42), ("PRTOUT", None)):
    a, b = read(old, name), read(new, name)
    if a == b:
        print(f"{name:8} identical, {len(a)} bytes")
    else:
        same = False
        print(f"{name:8} DIFFERENT: {len(a)} and {len(b)} bytes")
    report[name] = a == b

a, b = read(old, "ACCTOUT"), read(new, "ACCTOUT")
if a != b and len(a) == len(b):
    differing, total = 0, Decimal(0)
    largest = Decimal(0)
    for i in range(0, len(a), 80):
        x, y = Account(a[i:i + 80]), Account(b[i:i + 80])
        if x.balance != y.balance:
            differing += 1
            total += y.balance - x.balance
            largest = max(largest, abs(y.balance - x.balance))
    print(f"accounts with a different balance: {differing} of {len(a) // 80}; "
          f"sum of the differences {total} EUR, largest {largest} EUR")
    report.update(accounts=len(a) // 80, differing=differing, total=str(total), largest=str(largest))
elif a != b:
    print(f"the new master has {len(b) // 80} whole records, the old one {len(a) // 80}")
json.dump(report, open("compare.json", "w"))
sys.exit(0 if same else 1)
