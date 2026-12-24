# Case 32: JCL to a pipeline

The job around the interest run of [case 30](../30-cobol-to-java/): `INTQ`, eight steps of JCL that sort the
transactions of the quarter, run the program, hand the postings to the general ledger and the rejects to the back
office. And the same job as a pipeline of 187 lines of Python that starts the Java program of case 30.

The programs of a batch job say what is computed. The JCL around them decides what happens when a step ends with
4, when a file is already there, when the job is submitted twice, and which master is "the current one". Most of
that is not written as logic. It is in `COND=`, in `DISP=` and in `(0)` and `(+1)`.

A contract of 22 checks fills a directory with a master and transactions, submits one version and looks at what
other jobs and people would find afterwards. A translation of the JCL into a shell script, step by step, passes 11.

**No z/OS was involved.** The JCL runs under [`harness/jcl.py`](harness/jcl.py), an interpreter of 359 lines
written for this case from the rules in the IBM manuals. It is the author's reading of JCL, not IBM's
implementation. What that does and does not prove is listed under
[What is verified, and what is not](#what-is-verified-and-what-is-not).

| | Before | After |
|---|---|---|
| Job | `INTQ.jcl`, 8 steps | `intq.py`, 5 steps |
| Programs | SORT, INTRUN (COBOL), IEBGENER, IEFBR14 | a sort in the pipeline, INTRUN (Java 21) |
| "Run this step if..." | `COND=` on the step, tested against return codes | a condition per step, tested against the run record |
| A file that must not exist yet | `DISP=(NEW,CATLG,DELETE)` | `run.new(name)`: written beside the target, renamed when the step has ended |
| Current and new master | `MASTER(0)`, `MASTER(+1)`, resolved once per job | decided once per quarter and written into the run record |
| Cleaning up after return code 12 | a step of its own (`STEP025`) | nothing to clean: the files never appeared |
| After a failure | `RESTART=STEP030` on the job card, by the runbook | start the same command again |
| Rejected transactions | return code 4 | exit code 0, `"rejects": true` in the summary |
| Two copies at once | not possible: one job name, one job | a lock on the directory |
| Contract | 22 / 22 | 22 / 22, and 4 / 4 on what the host never did to a job |
| 20,000 accounts | | everything left for other jobs identical to the old job |

## Layout

```
before/INTQ.jcl     the job
harness/jcl.py      runs the job on a directory: COND, DISP, generations, RESTART, SORT, IEBGENER, IEFBR14
first-port/intq.sh  the job translated step by step into a shell script
after/intq.py       the pipeline
contract/           test_contract.py (22 checks, 4 platform checks, 2 differences on restart), job.py (submits a
                    version and reads what it left), faults/ (programs that die), parallel.py (20,000 accounts)
scripts/expect.py   the build is green only if the first port fails exactly as described
run.sh              builds the programs of case 30 and runs the contract or the parallel run
```

The interest run itself is not in this folder. `run.sh` compiles `INTRUN.cbl` of case 30 with GnuCOBOL for the
old job and builds the Java version of case 30 for the new ones.

## The job

```
STEP005  IEFBR14   delete the work file of an earlier attempt
STEP010  SORT      three sources of transactions by account number and value date, OPTION EQUALS
STEP020  INTRUN    MASTER(0) and the sorted transactions in; MASTER(+1), GLPOST.&QTR, REJECT.&QTR out
STEP025  IEFBR14   COND=((0,NE,STEP010),(4,GE,STEP020))   the run stopped: delete what it cataloged
STEP030  IEBGENER  COND=(4,LT)                            postings to the input of the general ledger
STEP040  IEBGENER  COND=((4,LT),(4,NE,STEP020))           rejects to the back office, if there are any
STEP050  IEBGENER  COND=(4,LT)                            MASTER(0), the master before the run, for audit
STEP090  IEBGENER  COND=ONLY                              a step abended: a line for operations
```

`INTRUN` ends with 0, with 4 if transactions were rejected, with 12 if the master is out of sequence and with 16
if the closing dates on its card are invalid.

## What the first port got wrong

`first-port/intq.sh` has one block per step, with the JCL statement as a comment above it. It carries over
`STEP025`. It knows that `COND` names the condition for *not* running a step. Eleven checks about ordinary
quarters and about return codes 12 and 16 pass. The eleven that fail:

| Check | What the old job does | What the first port does |
|---|---|---|
| c07 | `MASTER(0)` in `STEP050` is the master before the run, although `STEP020` has cataloged a new one: relative generations are resolved once per job | takes the newest file, which is the new master. The audit copy of "before" holds the interest |
| c08 | `SORT` compares characters as the host does: letters before digits | `sort` puts digits first. The transactions of internal accounts (`CPD...`) arrive after their accounts and are rejected |
| c09 | `OPTION EQUALS`: transactions with the same key stay in the order they were entered | `sort -k1.1,1.18` breaks ties by the rest of the record |
| c10 | return code 4 is a job that went through | exits with 4, and everything that starts scripts takes that for a failure |
| c11 | `COND=(4,LT)` bypasses the step if 4 is less than a return code: it runs after 4 | `if [ $MAXRC -lt 4 ]`: one reject in the quarter and the ledger gets no postings |
| c16 | a data set that is not there is a JCL error: the step does not run, the job ends | `cat` writes a message, the pipe ends with the exit code of `tr`, and the quarter is computed without that branch |
| c17 | after an abend `STEP090` runs and nothing else | "there are no abends here": the step was left out |
| c19 | `GLPOST.&QTR` is `DISP=NEW`. A second submission finds it and stops before `INTRUN` starts | `>` writes over it. The second submission credits the interest again |
| c20 | the input of the ledger is `DISP=NEW`: while the ledger has not read the last delivery, `STEP030` does not run | `cp` writes over a delivery nobody has read |
| c21 | `RESTART=STEP030` delivers, and nothing before it runs | there is no restart. Starting again means the interest again |
| c22 | the generation data group has `LIMIT(4)` | keeps every master ever written |

Two of these are one operator or one flag (`-lt` for `-le`, a missing `-s`). None produces an error message. Six of
them (c07, c08, c16, c19, c20, c21) leave wrong figures or lost data behind in a job that reports success or an
ordinary warning.

And three checks about what a host never did to a job, all failed by the first port:

| Check | What happens | What the first port does |
|---|---|---|
| p01 | the program ends with exit code 1 and half-written files (an uncaught exception in a JVM) | 1 is less than 4: the half master becomes the current one, half the postings go to the ledger |
| p02 | the job itself is killed in the middle and started again | the half master is the newest file, and the second start computes from it |
| p03 | a second copy is started while the first one works | takes the master the first copy has just written and credits the interest again |

## Twenty thousand accounts

`contract/parallel.py` takes the 20,000 accounts and 19,751 transactions of case 30, deals the transactions out
to the three sources and shuffles them, the same way every time. Each version gets its own copy.

| | Job | New master | Ledger input | Reject report | Audit copy |
|---|---|---|---|---|---|
| JCL job, COBOL program | completed | 1,600,000 bytes | 29,771 postings | 759 rejects | 1,600,000 bytes |
| Pipeline, Java program | completed | identical | identical | identical | identical |
| First port, Java program | failed (exit code 4) | 52 balances differ | not delivered | 895 rejects | not written |

The 136 additional rejects of the first port are transactions of internal accounts, whose numbers begin with letters.

## How the pipeline does it

**New means new.** A step asks for every file it creates. A file that is there already fails the step before it
starts working:

```python
def new(self, name, replace=False):
    """A file this step creates. It appears under its name when the step has ended, or not at all."""
    if os.path.exists(self.path(name)) and not replace:
        raise Failed(f"{name} is there already")
    self.staged[name] = self.path(f".{name}.part")
    return self.staged[name]
```

**All or nothing.** The program writes to the `.part` names. Only exit codes 0 and 4 lead to a rename. That is
`DISP=(NEW,CATLG,DELETE)` and `STEP025` in one rule, and it covers exit code 1 and a killed job as well. Several
files cannot be renamed at once, so the run record notes which ones are on their way, and the next start finishes
the renaming first (p04).

**Generations are decided once.** The first start of a quarter writes into the run record which master is the old
one and which name the new one gets. Every later step and every later start reads them from there.

**A condition per step.** The only one left is "the reject report runs if there were rejects". The other
`COND` parameters of the old job existed to route around a failed step, and a failed step ends the pipeline.

**Starting again is the restart.** The run record lists the steps that are done. A start skips them. A start for a
quarter that is completed does nothing and says so.

**Exit codes for a scheduler that knows two outcomes.** 0: the quarter is done, with or without rejects. 1: it is
not, start again after the fix. 3: another copy is working.

## What the old job does on a restart, and the pipeline does not

Two checks outside the contract. They state what each version is expected to do after the job failed in `STEP030`
and was submitted again with `RESTART=STEP030`.

| Check | JCL job | Pipeline |
|---|---|---|
| d01 | a `COND` test against a step that did not run in this job is ignored, so `STEP040` runs: in a quarter without rejects the back office gets an empty report | no report |
| d02 | in the restarted job `MASTER(0)` is the generation the failed job cataloged: the audit copy "before the run" is the master after it. The runbook would have to say: change `(0)` to `(-1)` by hand | the master before the run |

The pipeline does not reproduce these. Unlike the inherited arithmetic of case 30, they are not results that a
parallel run has to match; they are accidents of a restart.

## What is verified, and what is not

Verified in the build ([workflow](../../.github/workflows/case-32-jcl-to-pipeline.yml), ubuntu-24.04, GnuCOBOL
3.1.2, Temurin 21.0.13, Python 3.12.3):

| Check | Result |
|---|---|
| Contract, `INTQ.jcl` under `harness/jcl.py` with the COBOL program | 22 / 22 |
| Contract, first port with the Java program | 11 / 22 |
| Contract, pipeline with the Java program | 22 / 22 |
| Platform checks, first port | 0 / 3 |
| Platform checks, pipeline | 4 / 4 |
| Restart differences as described, JCL job and pipeline | 2 / 2 each |
| 20,000 accounts, JCL job and pipeline | five files identical |

The build is green only if the first port fails exactly the fourteen checks above.

Not verified:

- **z/OS.** `INTQ.jcl` was never submitted to JES. No z/OS, no emulator and no IBM utility ran. `harness/jcl.py`
  implements `COND`, `DISP`, relative generations and `RESTART` the way the author reads the JCL reference. Where
  that reading is wrong, the "before" column is wrong, and the contract with it. The rules it relies on are in
  the header of the file, so someone with a host can check them one by one.
- **The JCL itself.** A JCL error that z/OS would find (a column, a parameter the harness accepts and ignores
  such as `SPACE`, `UNIT` and `DCB`) is not found here.
- **DFSORT.** The sort is a few lines of Python that compare the keys in code page 273. The files are ISO-8859-1,
  as in case 30. What DFSORT does without `EQUALS` is "not defined"; the harness reverses such records to make
  that visible, DFSORT does something else.
- **Allocation.** That `DISP=NEW` for a cataloged name fails the step holds for SMS-managed data sets. Elsewhere
  the step can run and end with "NOT CATLGD 2". Space, volumes, `B37`, `S013`: not modeled.
- **Abends.** A program killed by a signal stands for an abend. System and user abend codes, `S0C7`, dumps and
  `COND=EVEN` were not exercised.
- **Enqueues and JES.** `DISP=OLD` locks nothing in the harness. That a second `INTQ` waits behind the first one
  is a property of JES that the contract assumes and does not test; p03 runs against the new versions only.
- **A scheduler.** Neither Control-M or TWS on the old side nor cron, Kubernetes or Airflow on the new one. The
  pipeline was started by the test, as a process. Its three exit codes are what a scheduler would have to act on.
- **A real job stream.** One job, no PROCs, no `INCLUDE`, no `IF/THEN/ELSE`, no symbols set by a scheduler, no
  job that waits for another, no tape, no checkpoints, no DB2 or IMS step.
- **A file system that is not local.** Rename and the lock are those of one Linux file system. Object storage and
  network file systems give other guarantees (case 24 is about that).
- **Conversion tools.** `first-port/intq.sh` was written by hand. Nothing here says what a JCL converter produces.

## Run it

GnuCOBOL 3 (`apt-get install gnucobol3`), JDK 21 with Maven, Python 3.

```bash
./run.sh before        # 22 / 22
./run.sh first-port    # 11 / 22, platform 0 / 3
./run.sh after         # 22 / 22, platform 4 / 4
./run.sh parallel      # 20,000 accounts: JCL job, pipeline, first port
```

## Case pages

- English: https://legacymodernizationhub.com/cases/jcl-migration-to-batch-pipeline/
- German: https://legacy-modernisierung.de/fallbeispiele/jcl-migration-zur-batch-pipeline/
