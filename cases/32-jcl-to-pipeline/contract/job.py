"""The test's own view of the job: a directory of data sets, a way to submit the version under test, and
readers for what it left behind. The checks do not know which version runs; this file does.

INTQ_VERSION   before | first-port | after
INTQ_PROGRAM   the command of the interest run (the COBOL program for before, the Java program otherwise)
"""
import json, os, shlex, subprocess, sys, tempfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
sys.path.insert(0, os.path.join(ROOT, "..", "30-cobol-to-java", "contract"))
from host import acct, txn, host_order, Account, Posting, Reject     # the file formats, from case 30

VERSION = os.environ.get("INTQ_VERSION")
PROGRAM = os.environ.get("INTQ_PROGRAM")
QUARTERS = [("20260630", "20260930", "Y26Q3"), ("20260930", "20261231", "Y26Q4"), ("20261231", "20270331", "Y27Q1"),
            ("20270331", "20270630", "Y27Q2"), ("20270630", "20270930", "Y27Q3")]
Q3 = QUARTERS[0]


class Outcome:
    def __init__(self, completed, log):
        self.completed, self.log = completed, log


class Job:
    def __init__(self, version=None, program=None):
        self.version, self.program = version or VERSION, program or PROGRAM
        self.tmp = tempfile.TemporaryDirectory()
        self.dir = os.path.join(self.tmp.name, "data"); os.mkdir(self.dir)
        self.write("BANK.INTQ.MASTER.gdg", json.dumps({"limit": 4, "scratch": True}).encode())
        for source in ("BR001", "BR002", "ONLINE"): self.source(source, [])
        self.failed_step = None

    # ---- what is there before the job ----
    def write(self, name, data):
        with open(os.path.join(self.dir, name), "wb") as f: f.write(data)

    def master(self, accounts, as_given=False):
        if not as_given: accounts = sorted(accounts, key=lambda a: host_order(a[0]))
        current = self.generations()
        self.write(current[-1] if current else "BANK.INTQ.MASTER.G0001V00", b"".join(a[1] for a in accounts))

    def source(self, name, txns):
        """The transactions of one source in the order they were entered."""
        self.write("BANK.TXN.Q." + name, b"".join(t[2] for t in txns))

    def remove(self, name): os.remove(os.path.join(self.dir, name))

    # ---- the job ----
    def command(self, quarter):
        last, this, qtr = quarter
        if self.version == "before":
            return [sys.executable, os.path.join(ROOT, "harness", "jcl.py"), os.path.join(ROOT, "before", "INTQ.jcl"),
                    "--catalog", self.dir, "--sysout", os.path.join(self.tmp.name, "sysout"),
                    "--summary", os.path.join(self.tmp.name, "summary.json"),
                    "--set", "LAST=" + last, "--set", "THIS=" + this, "--set", "QTR=" + qtr]
        if self.version == "first-port":
            return ["bash", os.path.join(ROOT, "first-port", "intq.sh"), self.dir, last, this, qtr]
        return [sys.executable, os.path.join(ROOT, "after", "intq.py"), "--data", self.dir,
                "--last", last, "--this", this, "--quarter", qtr]

    def start(self, quarter=Q3, fault=None, restart=False, env=None):
        program = os.path.join(HERE, "faults", fault + ".sh") if fault else self.program
        command = self.command(quarter)
        if self.version == "before":
            command += ["--pgm", "INTRUN=" + program]
            # The runbook in INTQ.jcl: a job that failed in STEP030 or later is submitted with RESTART.
            if restart and self.failed_step: command += ["--restart", self.failed_step]
        environment = dict(os.environ, REAL_INTRUN=self.program, INTQ_INTRUN=program, **(env or {}))
        return subprocess.Popen(command, env=environment, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)

    def finish(self, process):
        log = process.communicate(timeout=300)[0].decode("latin-1")
        if self.version == "before":
            summary = json.load(open(os.path.join(self.tmp.name, "summary.json")))
            self.failed_step = summary.get("failed")
            return Outcome(summary["ended"] == "NORMAL" and summary["maxcc"] <= 4, log)
        return Outcome(process.returncode == 0, log)

    def submit(self, quarter=Q3, **how):
        return self.finish(self.start(quarter, **how))

    # ---- what is there after the job ----
    def read(self, name):
        path = os.path.join(self.dir, name)
        return open(path, "rb").read() if os.path.exists(path) else None

    def generations(self):
        return sorted(f for f in os.listdir(self.dir) if f.startswith("BANK.INTQ.MASTER.G") and f.endswith("V00"))

    def current_master(self): return self.read(self.generations()[-1])

    def accounts(self, data=None):
        data = self.current_master() if data is None else data
        return {a.no: a for a in (Account(data[i:i + 80]) for i in range(0, len(data) - 79, 80))}

    def balance(self, no): return self.accounts()[no].balance

    def ledger_input(self):
        data = self.read("BANK.GL.INPUT.INTQ")
        return None if data is None else [Posting(data[i:i + 40]) for i in range(0, len(data) - 39, 40)]

    def reject_report(self, quarter=Q3):
        data = self.read("BANK.BO.REJECTS." + quarter[2])
        return None if data is None else [Reject(data[i:i + 42]) for i in range(0, len(data) - 41, 42)]

    def picked_up_by_the_ledger(self): self.remove("BANK.GL.INPUT.INTQ")

    def state(self):
        """Everything other jobs and people see: the masters, the delivery to the ledger, the reports."""
        names = self.generations() + sorted(f for f in os.listdir(self.dir)
                                            if f.startswith(("BANK.GL.", "BANK.BO.", "BANK.AUDIT.")))
        return {n: self.read(n) for n in names}
