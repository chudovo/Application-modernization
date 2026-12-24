"""The contract of the job INTQ. Every check fills a directory with a master and the transactions of three
sources, submits the version named by INTQ_VERSION and looks at what other jobs and people would find
afterwards. The checks do not know which version runs.

The checks named p.. are about things the host never did to a job. They run against the new versions only.

    INTQ_VERSION=before INTQ_PROGRAM=../build/intrun python3 test_contract.py
"""
import json, os, sys, time, unittest
from decimal import Decimal as D
from job import Job, acct, txn, QUARTERS, Q3, VERSION

NO_TAX = "801.00"
A, B, INTERNAL = "1000000001", "1000000002", "CPD0000001"


def ordinary():
    """Two accounts, one deposit: 7 200.00 becomes 12 030.00 and 10 000.00 becomes 10 031.25."""
    job = Job()
    job.master([acct(A, "7200.00", exempt=NO_TAX), acct(B, "10000.00", exempt=NO_TAX)])
    job.source("BR001", [txn(A, "20260815", "4800.00")])
    return job


def with_rejects():
    job = ordinary()
    job.source("ONLINE", [txn("1000000009", "20260815", "50.00")])
    return job


def clean_run():
    job = ordinary(); job.submit(); return job.state()


class Contract(unittest.TestCase):

    # ---- an ordinary quarter ----

    def test_c01_the_quarter_ends_with_a_new_master_that_carries_the_interest(self):
        job = ordinary()
        self.assertTrue(job.submit().completed)
        self.assertEqual(2, len(job.generations()))
        self.assertEqual(D("12030.00"), job.balance(A))
        self.assertEqual(D("10031.25"), job.balance(B))

    def test_c02_the_master_before_the_run_is_kept_one_generation_back(self):
        job = ordinary(); before = job.current_master()
        job.submit()
        self.assertEqual(before, job.read(job.generations()[-2]))

    def test_c03_the_transactions_of_all_three_sources_are_applied(self):
        job = Job()
        job.master([acct(A, "1000.00", exempt=NO_TAX)])
        job.source("BR001", [txn(A, "20260930", "100.00")])
        job.source("BR002", [txn(A, "20260930", "20.00")])
        job.source("ONLINE", [txn(A, "20260930", "3.00")])
        self.assertTrue(job.submit().completed)
        self.assertEqual(D("1126.12"), job.balance(A))      # 1 123.00 and 3.12 interest on 1 000.00

    def test_c04_a_source_without_transactions_is_no_error(self):
        job = Job()
        job.master([acct(B, "10000.00", exempt=NO_TAX)])
        self.assertTrue(job.submit().completed)
        self.assertEqual(D("10031.25"), job.balance(B))

    def test_c05_the_postings_of_the_run_are_delivered_to_the_ledger(self):
        job = ordinary(); job.submit()
        self.assertEqual([(A, "ZH", D("30.00")), (B, "ZH", D("31.25"))], [(p.no, p.code, p.amount) for p in job.ledger_input()])

    def test_c06_without_rejects_the_back_office_gets_no_report(self):
        job = ordinary(); job.submit()
        self.assertIsNone(job.reject_report())

    def test_c07_the_audit_copy_is_the_master_before_the_run(self):
        job = ordinary(); before = job.current_master()
        job.submit()
        self.assertEqual(before, job.read("BANK.AUDIT.MASTER.Y26Q3"))

    # ---- the sort in front of the run ----

    def test_c08_internal_accounts_begin_with_letters_and_come_before_the_digits(self):
        job = Job()
        job.master([acct(A, "7200.00", exempt=NO_TAX), acct(INTERNAL, "0.00", product="GIR")])
        job.source("BR001", [txn(A, "20260815", "4800.00"), txn(INTERNAL, "20260930", "250.00")])
        self.assertTrue(job.submit().completed)
        self.assertEqual(D("250.00"), job.balance(INTERNAL))
        self.assertEqual(D("12030.00"), job.balance(A))
        self.assertIsNone(job.reject_report())

    def test_c09_transactions_of_one_account_and_day_stay_in_the_order_they_were_entered(self):
        job = Job()
        job.master([acct(A, "100.00", status="C", closed="20250311")])
        entered = [txn(A, "20260815", "30.00", info="SLIP 1"), txn(A, "20260815", "10.00", info="SLIP 2"),
                   txn(A, "20260815", "20.00", info="SLIP 3")]
        job.source("BR002", entered)
        job.submit()
        self.assertEqual([t[2] for t in entered], [r.raw[:40] for r in job.reject_report()])

    # ---- rejected transactions ----

    def test_c10_a_quarter_with_rejected_transactions_is_a_completed_quarter(self):
        job = with_rejects()
        self.assertTrue(job.submit().completed)
        self.assertEqual(D("12030.00"), job.balance(A))

    def test_c11_with_rejected_transactions_the_postings_still_go_to_the_ledger(self):
        job = with_rejects(); job.submit()
        self.assertEqual(2, len(job.ledger_input() or []))

    def test_c12_the_back_office_gets_the_rejected_transactions_with_the_reason(self):
        job = with_rejects(); job.submit()
        self.assertEqual([("1000000009", "NA")], [(r.no, r.reason) for r in job.reject_report()])

    # ---- runs that stop ----

    def test_c13_a_master_out_of_sequence_fails_the_job_and_leaves_everything_as_it_was(self):
        job = ordinary()
        job.master([acct(B, "10000.00", exempt=NO_TAX), acct(A, "7200.00", exempt=NO_TAX)], as_given=True)
        before = job.state()
        self.assertFalse(job.submit().completed)
        self.assertEqual(before, job.state())

    def test_c14_after_the_master_is_repaired_the_same_quarter_goes_through(self):
        job = ordinary()
        job.master([acct(B, "10000.00", exempt=NO_TAX), acct(A, "7200.00", exempt=NO_TAX)], as_given=True)
        job.submit()
        job.master([acct(A, "7200.00", exempt=NO_TAX), acct(B, "10000.00", exempt=NO_TAX)])
        self.assertTrue(job.submit().completed)
        self.assertEqual(clean_run(), job.state())

    def test_c15_closing_dates_in_the_wrong_order_fail_the_job_and_leave_everything_as_it_was(self):
        job = ordinary(); before = job.state()
        self.assertFalse(job.submit(("20260930", "20260630", "Y26Q3")).completed)
        self.assertEqual(before, job.state())
        self.assertTrue(job.submit().completed)
        self.assertEqual(clean_run(), job.state())

    def test_c16_a_missing_source_fails_the_job_before_anything_is_done(self):
        job = ordinary(); job.remove("BANK.TXN.Q.BR002"); before = job.state()
        self.assertFalse(job.submit().completed)
        self.assertEqual(before, job.state())

    def test_c17_a_run_that_dies_in_the_middle_leaves_nothing_behind_and_operations_are_told(self):
        job = ordinary(); before = job.state()
        self.assertFalse(job.submit(fault="dies-midway").completed)
        self.assertEqual(before, job.state())
        self.assertIn(b"INTQ Y26Q3", job.read("BANK.OPS.ALERT.INTQ") or b"")

    def test_c18_after_a_run_that_died_the_job_is_submitted_again_and_goes_through(self):
        job = ordinary()
        job.submit(fault="dies-midway")
        self.assertTrue(job.submit().completed)
        self.assertEqual(clean_run(), job.state())

    # ---- twice, and again ----

    def test_c19_submitting_a_finished_quarter_again_changes_nothing(self):
        job = ordinary(); job.submit(); after_first = job.state()
        job.submit()
        self.assertEqual(after_first, job.state())
        job.picked_up_by_the_ledger()
        job.submit()
        self.assertEqual(D("12030.00"), job.balance(A))
        self.assertIsNone(job.ledger_input())

    def test_c20_a_delivery_the_ledger_has_not_read_yet_is_not_overwritten(self):
        job = ordinary()
        job.write("BANK.GL.INPUT.INTQ", b"POSTINGS OF ANOTHER JOB, NOT YET READ   ")
        self.assertFalse(job.submit().completed)
        self.assertEqual(b"POSTINGS OF ANOTHER JOB, NOT YET READ   ", job.read("BANK.GL.INPUT.INTQ"))

    def test_c21_once_the_ledger_has_read_it_the_job_is_restarted_and_only_delivers(self):
        job = with_rejects()
        job.write("BANK.GL.INPUT.INTQ", b"POSTINGS OF ANOTHER JOB, NOT YET READ   ")
        job.submit()
        job.picked_up_by_the_ledger()
        self.assertTrue(job.submit(restart=True).completed)
        self.assertEqual(2, len(job.generations()))
        self.assertEqual(D("12030.00"), job.balance(A))
        self.assertEqual([(A, D("30.00")), (B, D("31.25"))], [(p.no, p.amount) for p in job.ledger_input()])
        self.assertEqual([("1000000009", "NA")], [(r.no, r.reason) for r in job.reject_report()])

    def test_c22_four_generations_of_the_master_are_kept_and_the_fifth_goes(self):
        job = Job()
        job.master([acct(B, "10000.00", exempt="9000.00")])
        for quarter in QUARTERS:
            self.assertTrue(job.submit(quarter).completed)
            job.picked_up_by_the_ledger()
        self.assertEqual(["BANK.INTQ.MASTER.G%04dV00" % n for n in (3, 4, 5, 6)], job.generations())

    # ---- what the host never did to a job ----

    @unittest.skipIf(VERSION == "before", "the new platform only")
    def test_p01_a_program_that_ends_with_exit_code_1_has_not_done_the_quarter(self):
        job = ordinary(); before = job.state()
        self.assertFalse(job.submit(fault="exits-one").completed)
        self.assertEqual(before, job.state())

    @unittest.skipIf(VERSION == "before", "the new platform only")
    def test_p02_a_job_killed_in_the_middle_is_started_again_and_does_everything_once(self):
        job = ordinary()
        job.submit(fault="kills-the-job")
        self.assertTrue(job.submit().completed)
        self.assertEqual(clean_run(), job.state())

    @unittest.skipIf(VERSION == "before", "the new platform only")
    def test_p03_a_second_copy_started_while_the_first_one_works_does_nothing(self):
        job = ordinary()
        first = job.start(fault="slow")
        deadline = time.time() + 20
        while len(os.listdir(job.dir)) < 7 and time.time() < deadline: time.sleep(0.05)   # the first copy is at work
        time.sleep(1)
        second = job.submit()
        self.assertTrue(job.finish(first).completed)
        self.assertEqual(clean_run(), job.state())

    @unittest.skipIf(VERSION != "after", "a mechanism only the pipeline has")
    def test_p04_a_job_killed_while_it_puts_its_files_in_place_is_started_again_and_finishes(self):
        job = ordinary()
        job.submit(env={"INTQ_FAULT": "commit-interest"})
        self.assertTrue(job.submit().completed)
        self.assertEqual(clean_run(), job.state())


class Differences(unittest.TestCase):
    """Two things the old job does on a restart that the pipeline does not do. Not part of the contract: each
    check states what the version under test is expected to do."""

    def restarted(self):
        job = ordinary(); before = job.current_master()
        job.write("BANK.GL.INPUT.INTQ", b"POSTINGS OF ANOTHER JOB, NOT YET READ   ")
        job.submit(); job.picked_up_by_the_ledger()
        self.assertTrue(job.submit(restart=True).completed)
        return job, before

    def test_d01_restarted_without_rejects_the_old_job_sends_an_empty_report(self):
        job, _ = self.restarted()
        # A COND test against a step that did not run in this job is ignored, so STEP040 runs.
        self.assertEqual([] if VERSION == "before" else None, job.reject_report())

    def test_d02_restarted_the_old_job_takes_the_new_master_for_the_one_before_the_run(self):
        job, before = self.restarted()
        # In the restarted job MASTER(0) is the generation the failed job cataloged.
        self.assertEqual(job.current_master() if VERSION == "before" else before, job.read("BANK.AUDIT.MASTER.Y26Q3"))


class Reporter(unittest.TextTestResult):
    def addSuccess(self, test):
        super().addSuccess(test); print("  ok    ", test._testMethodName[5:].replace("_", " ", 1).replace("_", " "), flush=True)
    def addFailure(self, test, err):
        super().addFailure(test, err); print("  FAILED", test._testMethodName[5:].replace("_", " ", 1).replace("_", " "), flush=True)
    addError = addFailure


if __name__ == "__main__":
    loader = unittest.TestLoader()
    names = [n for n in loader.getTestCaseNames(Contract)
             if not n.startswith("test_p") or VERSION == "after" or (VERSION == "first-port" and n[5:8] != "p04")]
    differences = list(loader.getTestCaseNames(Differences)) if VERSION != "first-port" else []
    suite = unittest.TestSuite([Contract(n) for n in names] + [Differences(n) for n in differences])
    result = unittest.TextTestRunner(resultclass=Reporter, verbosity=0, stream=open("/dev/null", "w")).run(suite)
    failed = sorted(t._testMethodName[5:8] for t, _ in result.failures + result.errors)
    if "-v" in sys.argv:
        for t, trace in result.failures + result.errors:
            print("\n" + t._testMethodName + "\n" + trace.strip().splitlines()[-1][:300])
    contract = [n for n in names if n.startswith("test_c")]; platform = [n for n in names if n.startswith("test_p")]
    c_failed = [f for f in failed if f.startswith("c")]; p_failed = [f for f in failed if f.startswith("p")]
    print(f"{VERSION}: contract {len(contract) - len(c_failed)} / {len(contract)}"
          + (f", platform {len(platform) - len(p_failed)} / {len(platform)}" if platform else "")
          + (f", restart as described {len(differences) - len([f for f in failed if f.startswith('d')])} / {len(differences)}" if differences else ""))
    json.dump({"version": VERSION, "contract": len(contract), "platform": len(platform), "failed": failed},
              open("result.json", "w"))
    sys.exit(1 if failed else 0)
