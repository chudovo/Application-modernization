#!/usr/bin/env python3
"""INTQ, the quarterly interest job, as a pipeline.

    intq.py --data DIR --last 20260630 --this 20260930 --quarter Y26Q3

Whatever starts it (cron, a Kubernetes Job, an Airflow task) needs to know three things:
  exit code 0   the quarter is done. Rejected transactions are a result, not a failure; the summary says whether there were any.
  exit code 1   the quarter is not done. Fix the cause and start the same command again: it carries on.
  exit code 3   another copy is working on this directory.

What JCL and the catalog did for the old job is written out here:
  new means new      a step may not write over a file that is there (DISP=NEW)
  all or nothing     a step writes beside its targets and renames at the end (DISP=(NEW,CATLG,DELETE));
                     this also covers return code 12, where the old job needed a step to clean up
  generations        which master is "the current one" and which is "the new one" is decided once and
                     written into the run record, so a second start means the same files (GDG)
  conditions         each step says which outcomes of the interest run it runs after (COND)
  one at a time      a lock on the directory (the job name in JES)
"""
import argparse, fcntl, glob, json, os, shlex, shutil, subprocess, sys

HOST = "cp273"                  # the order of the host: letters before digits
KEEP_GENERATIONS = 4            # LIMIT(4) of the generation data group
SOURCES = ["BANK.TXN.Q.BR001", "BANK.TXN.Q.BR002", "BANK.TXN.Q.ONLINE"]
OK, REJECTS = 0, 4              # the two return codes of INTRUN after which the quarter goes on


class Failed(Exception):
    pass


class Run:
    """One quarter. The record is rewritten after every step, so a second start knows where the first one stopped."""

    def __init__(self, data, last, this, quarter):
        self.data, self.file = data, os.path.join(data, f"INTQ.RUN.{quarter}.json")
        self.staged = {}
        if os.path.exists(self.file):
            self.record = json.load(open(self.file))
            same = (self.record["last"], self.record["this"]) == (last, this)
            if not same and "interest" in self.record["done"]:
                raise Failed(f"{quarter} was run from {self.record['last']} to {self.record['this']}")
            if not same: self.record = None
            elif "committing" in self.record: self.finish_commit()
        else:
            self.record = None
        if self.record is None:
            current = self.generations()
            if not current: raise Failed("there is no master")
            number = int(current[-1][-7:-3])
            self.record = {"quarter": quarter, "last": last, "this": this, "status": "running", "done": [],
                           "old_master": current[-1], "new_master": f"BANK.INTQ.MASTER.G{number + 1:04d}V00"}

    def path(self, name): return os.path.join(self.data, name)

    def generations(self): return sorted(os.path.basename(p) for p in glob.glob(self.path("BANK.INTQ.MASTER.G????V00")))

    def save(self):
        with open(self.file + ".part", "w") as f:
            json.dump(self.record, f, indent=1); f.flush(); os.fsync(f.fileno())
        os.replace(self.file + ".part", self.file)

    def new(self, name, replace=False):
        """A file this step creates. It appears under its name when the step has ended, or not at all."""
        if os.path.exists(self.path(name)) and not replace:
            raise Failed(f"{name} is there already")
        self.staged[name] = self.path(f".{name}.part")
        return self.staged[name]

    def commit(self, step):
        """Several files cannot be renamed at once. The record says which ones are on their way, and a start
        that finds this note finishes the renaming before it does anything else."""
        for part in self.staged.values():
            if not os.path.exists(part): open(part, "wb").close()
        self.record["committing"] = {"step": step, "files": sorted(self.staged)}
        self.save()
        self.finish_commit()

    def finish_commit(self):
        note = self.record["committing"]
        for name in note["files"]:
            part = self.path(f".{name}.part")
            if os.path.exists(part): os.replace(part, self.path(name))
            if os.environ.get("INTQ_FAULT") == "commit-" + note["step"]: os.kill(os.getpid(), 9)     # for the test of a half commit
        self.staged = {}
        if note["step"] not in self.record["done"]: self.record["done"].append(note["step"])
        del self.record["committing"]
        self.save()

    def discard(self):
        for part in self.staged.values():
            if os.path.exists(part): os.remove(part)
        self.staged = {}


def sort_transactions(run):
    """STEP010. Keys in the order of the host; records with equal keys stay in the order they arrived."""
    data = b"".join(open(run.path(s), "rb").read() for s in SOURCES)
    records = [data[i:i + 40] for i in range(0, len(data), 40)]
    records.sort(key=lambda r: r[0:18].decode("latin-1").encode(HOST, "replace"))     # sort() is stable
    with open(run.new("BANK.INTQ.TXNSORT", replace=True), "wb") as f: f.write(b"".join(records))


def interest(run):
    """STEP020 and STEP025. Any exit code other than 0 and 4 leaves nothing behind."""
    q, env = run.record["quarter"], dict(os.environ)
    env.update(DD_ACCTIN=run.path(run.record["old_master"]), DD_TXNIN=run.path("BANK.INTQ.TXNSORT"),
               DD_ACCTOUT=run.new(run.record["new_master"]), DD_GLOUT=run.new(f"BANK.INTQ.GLPOST.{q}"),
               DD_REJOUT=run.new(f"BANK.INTQ.REJECT.{q}"), DD_PRTOUT=run.path(f"INTQ.PROTOCOL.{q}"))
    card = (run.record["last"] + run.record["this"] + "\n").encode()
    with open(run.path(f"INTQ.CONSOLE.{q}"), "wb") as console:
        code = subprocess.run(shlex.split(os.environ["INTQ_INTRUN"]), input=card, env=env,
                              stdout=console, stderr=subprocess.STDOUT).returncode
    if code not in (OK, REJECTS):
        raise Failed(f"the interest run ended with {code}")
    run.record["rejects"] = code == REJECTS


def deliver_postings(run):
    """STEP030. The ledger deletes its input when it has read it; until then nothing may be put in its place."""
    shutil.copyfile(run.path(f"BANK.INTQ.GLPOST.{run.record['quarter']}"), run.new("BANK.GL.INPUT.INTQ"))


def reject_report(run):
    """STEP040."""
    q = run.record["quarter"]
    shutil.copyfile(run.path(f"BANK.INTQ.REJECT.{q}"), run.new(f"BANK.BO.REJECTS.{q}"))


def audit_copy(run):
    """STEP050. The master before the run is the one named in the run record, not the newest one."""
    shutil.copyfile(run.path(run.record["old_master"]), run.new(f"BANK.AUDIT.MASTER.{run.record['quarter']}"))


def roll_off(run):
    for old in run.generations()[:-KEEP_GENERATIONS]: os.remove(run.path(old))


# name, function, runs when
PIPELINE = [
    ("sort",     sort_transactions, lambda r: True),
    ("interest", interest,          lambda r: True),
    ("postings", deliver_postings,  lambda r: True),
    ("rejects",  reject_report,     lambda r: r["rejects"]),
    ("audit",    audit_copy,        lambda r: True),
]


def main():
    ap = argparse.ArgumentParser()
    for name in ("data", "last", "this", "quarter"): ap.add_argument("--" + name, required=True)
    a = ap.parse_args()

    lock = open(os.path.join(a.data, "INTQ.lock"), "w")
    try: fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
    except OSError:
        print(json.dumps({"status": "locked"})); return 3

    step = "start"
    try:
        for source in SOURCES:
            if not os.path.exists(os.path.join(a.data, source)): raise Failed(f"{source} is missing")
            if os.path.getsize(os.path.join(a.data, source)) % 40: raise Failed(f"{source} is not made of 40-byte records")
        run = Run(a.data, a.last, a.this, a.quarter)
        for part in glob.glob(os.path.join(a.data, ".*.part")): os.remove(part)     # left by a killed run
        if run.record["status"] == "completed":
            print(json.dumps({"status": "completed", "quarter": a.quarter, "note": "nothing to do"})); return 0
        for step, function, wanted in PIPELINE:
            if step in run.record["done"] and step != "sort": continue
            if step == "sort" and "interest" in run.record["done"]: continue
            if not wanted(run.record): continue
            try: function(run)
            except BaseException: run.discard(); raise
            run.commit(step)
        roll_off(run)
        run.record["status"] = "completed"; run.save()
        print(json.dumps({"status": "completed", "quarter": a.quarter, "rejects": run.record["rejects"],
                          "master": run.record["new_master"]}))
        return 0
    except (Failed, OSError) as e:
        with open(os.path.join(a.data, "BANK.OPS.ALERT.INTQ"), "a") as f: f.write(f"INTQ {a.quarter} FAILED AT {step}: {e}\n")
        print(json.dumps({"status": "failed", "quarter": a.quarter, "step": step, "reason": str(e)}))
        return 1


if __name__ == "__main__":
    sys.exit(main())
