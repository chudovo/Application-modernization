"""The old job and the new ones on the 20 000 accounts of case 30.

The transactions of case 30 are dealt out to the three sources and shuffled, the same way every time. Then the
JCL job with the COBOL program, the pipeline with the Java program and the first port with the Java program
each get their own copy, and everything they leave for other jobs and people is compared.

    INTQ_OLD=<COBOL program> INTQ_NEW=<Java program> python3 parallel.py
"""
import json, os, random, subprocess, sys, tempfile
from job import Job, Q3, HERE

CASE30 = os.path.join(HERE, "..", "..", "30-cobol-to-java", "contract")

with tempfile.TemporaryDirectory() as src:
    print("input:", subprocess.run([sys.executable, "volume.py", src], cwd=CASE30, capture_output=True, text=True, check=True).stdout.strip())
    master = open(os.path.join(src, "ACCTIN"), "rb").read()
    txns = open(os.path.join(src, "TXNIN"), "rb").read()
records = [txns[i:i + 40] for i in range(0, len(txns), 40)]
rnd = random.Random(32)
sources = {"BR001": [], "BR002": [], "ONLINE": []}
for record in records: sources[rnd.choice(sorted(sources))].append(record)
for name in sources: rnd.shuffle(sources[name])
print("sources:", ", ".join(f"{name} {len(r)}" for name, r in sources.items()), "transactions, in no order")


def run(version, program):
    job = Job(version, program)
    job.write("BANK.INTQ.MASTER.G0001V00", master)
    for name, r in sources.items(): job.write("BANK.TXN.Q." + name, b"".join(r))
    outcome = job.submit(Q3)
    return job, outcome


old, old_outcome = run("before", os.environ["INTQ_OLD"])
report = {}
for version in ("after", "first-port"):
    new, outcome = run(version, os.environ["INTQ_NEW"])
    a, b = old.state(), new.state()
    print(f"\n{version}: {'completed' if outcome.completed else 'FAILED'} (the old job: {'completed' if old_outcome.completed else 'FAILED'})")
    same = outcome.completed == old_outcome.completed
    for name in sorted(set(a) | set(b)):
        x, y = a.get(name), b.get(name)
        verdict = "identical" if x == y else "MISSING" if y is None else "NOT EXPECTED" if x is None else "DIFFERENT"
        same = same and x == y
        print(f"  {name:28} {verdict:10} {len(x) if x is not None else '-':>9} {len(y) if y is not None else '-':>9} bytes")
    x, y = old.accounts(), new.accounts()
    differing = sum(1 for no in x if no not in y or x[no].balance != y[no].balance)
    rejects = len(new.read("BANK.INTQ.REJECT.Y26Q3") or b"") // 42
    old_rejects = len(old.read("BANK.INTQ.REJECT.Y26Q3")) // 42
    print(f"  accounts with a different balance: {differing} of {len(x)}; rejected transactions: {rejects} (the old job: {old_rejects})")
    report[version] = {"same": same, "completed": outcome.completed, "differing": differing, "rejects": rejects,
                       "old_rejects": old_rejects, "delivered": new.ledger_input() is not None}
json.dump(report, open("parallel.json", "w"))
sys.exit(0 if report["after"]["same"] else 1)
