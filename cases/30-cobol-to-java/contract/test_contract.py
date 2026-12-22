"""The contract of the interest run. Every check builds the two input files, runs the version named by the
environment variable INTRUN and reads the files it wrote. The checks do not know which version runs.

The period of every check is the third quarter of 2026: last closing 30.06., this closing 30.09., 90 days.
Rates in the program: SPB 1.25 % credit, TAG 2.10 % credit, GIR 11.75 % debit, anything else 0.50 % and 12.50 %.

    INTRUN=../before/build/intrun python3 test_contract.py
"""
import json, sys, unittest
from decimal import Decimal as D
from host import acct, txn, run, ENCODING

NO_TAX = "801.00"  # an exemption order large enough that no tax is due


class Contract(unittest.TestCase):

    # ---- what the run does on an ordinary day ----

    def test_c01_an_untouched_account_earns_interest_for_ninety_days(self):
        r = run([acct("1000000001", "10000.00", exempt=NO_TAX)])
        a = r.account("1000000001")
        self.assertEqual(0, r.rc)
        self.assertEqual(D("10031.25"), a.balance)       # 10 000.00 x 90 / 100 = 9 000; 9 000 x 1.25 / 360
        self.assertEqual(D("31.25"), a.ytd)
        self.assertEqual(D("769.75"), a.exempt)

    def test_c02_a_deposit_splits_the_period(self):
        r = run([acct("1000000001", "7200.00", exempt=NO_TAX)], [txn("1000000001", "20260815", "4800.00")])
        self.assertEqual(D("12030.00"), r.account("1000000001").balance)    # 3 240 + 5 400 = 8 640 -> 30.00

    def test_c03_a_withdrawal_carries_its_sign_on_the_last_digit(self):
        r = run([acct("1000000001", "8000.00", product="TAG", exempt=NO_TAX)],
                [txn("1000000001", "20260730", "-4000.00", code="AZ")])
        self.assertEqual(D("4028.00"), r.account("1000000001").balance)     # 2 400 + 2 400 = 4 800 -> 28.00

    def test_c04_an_overdrawn_account_pays_debit_interest(self):
        r = run([acct("1000000001", "-1200.00", product="GIR")])
        self.assertEqual(D("-1235.25"), r.account("1000000001").balance)
        self.assertEqual([("ZS", D("-35.25"))], r.postings_of("1000000001"))

    def test_c05_debit_interest_is_rounded_away_from_zero(self):
        r = run([acct("1000000001", "-1000.00", product="GIR")])
        self.assertEqual(D("-1029.38"), r.account("1000000001").balance)    # -900 x 11.75 / 360 = -29.375

    def test_c06_tax_and_surcharge_are_posted_with_the_interest(self):
        r = run([acct("1000000001", "12800.00", branch="047")])
        self.assertEqual(D("12829.45"), r.account("1000000001").balance)    # 40.00 - 10.00 - 0.55
        self.assertEqual([("ZH", D("40.00")), ("KE", D("-10.00")), ("SO", D("-0.55"))], r.postings_of("1000000001"))
        self.assertEqual(["047", "047", "047"], [p.branch for p in r.postings])
        self.assertEqual(["0001", "0002", "0003"], [p.seq for p in r.postings])
        self.assertEqual({"20260930"}, {p.date for p in r.postings})

    def test_c07_the_exemption_order_is_used_up_first(self):
        r = run([acct("1000000001", "12800.00", exempt="32.00")])
        a = r.account("1000000001")
        self.assertEqual(D("12837.89"), a.balance)                          # taxable 8.00: 2.00 and 0.11
        self.assertEqual(D("0.00"), a.exempt)

    def test_c08_an_unknown_product_gets_the_default_rate(self):
        r = run([acct("1000000001", "7200.00", product="XY9", exempt=NO_TAX)])
        self.assertEqual(D("7209.00"), r.account("1000000001").balance)     # 6 480 x 0.50 / 360

    def test_c09_an_account_opened_or_closed_in_the_period_earns_for_its_days(self):
        r = run([acct("1000000001", "12800.00", opened="20260815", exempt=NO_TAX),
                 acct("1000000002", "12800.00", closed="20260815", exempt=NO_TAX)])
        self.assertEqual(D("12820.00"), r.account("1000000001").balance)    # 45 days each
        self.assertEqual(D("12820.00"), r.account("1000000002").balance)

    def test_c10_a_transaction_without_an_account_is_rejected_and_the_run_ends_with_4(self):
        r = run([acct("1000000001", "7200.00", exempt=NO_TAX)],
                [txn("1000000000", "20260815", "50.00"), txn("1000000001", "20260815", "4800.00"),
                 txn("1000000007", "20260815", "50.00")])
        self.assertEqual(4, r.rc)
        self.assertEqual([("1000000000", "NA"), ("1000000007", "NA")], [(j.no, j.reason) for j in r.rejects])
        self.assertEqual(D("12030.00"), r.account("1000000001").balance)

    def test_c11_an_amount_or_a_date_that_is_no_number_is_rejected(self):
        r = run([acct("1000000001", "10000.00", exempt=NO_TAX)],
                [txn("1000000001", "20260801", "", raw_amount=""), txn("1000000001", "2026O815", "100.00")])
        self.assertEqual(4, r.rc)
        self.assertEqual(["AM", "DT"], [j.reason for j in r.rejects])
        self.assertEqual(D("10031.25"), r.account("1000000001").balance)

    def test_c12_a_closed_account_is_copied_and_its_transactions_rejected(self):
        before = acct("1000000001", "250.00", status="C", closed="20250311")
        r = run([before], [txn("1000000001", "20260815", "10.00")])
        self.assertEqual(before[1], r.master)
        self.assertEqual(["CL"], [j.reason for j in r.rejects])
        self.assertEqual([], r.postings)

    def test_c13_a_master_file_out_of_sequence_stops_the_run_with_12(self):
        r = run([acct("1000000002", "100.00"), acct("1000000001", "100.00")], as_given=True)
        self.assertEqual(12, r.rc)
        self.assertIn("ACCTIN OUT OF SEQUENCE AT 1000000001", r.console)

    def test_c14_an_invalid_card_ends_with_16_and_writes_nothing(self):
        r = run([acct("1000000001", "100.00")], card="2026093020260630")
        self.assertEqual(16, r.rc)
        self.assertIn("SYSIN CARD INVALID", r.console)
        self.assertEqual(b"", r.master)

    def test_c15_the_protocol_carries_the_control_totals(self):
        r = run([acct("1000000001", "12800.00"), acct("1000000002", "7200.00", exempt=NO_TAX)],
                [txn("1000000002", "20260815", "4800.00"), txn("1000000009", "20260815", "1.00")])
        self.assertEqual(["INTRUN  INTEREST RUN FROM 20260630 TO 20260930",
                          "ACCOUNTS READ                   2",
                          "TRANSACTIONS APPLIED            1",
                          "TRANSACTIONS REJECTED           1",
                          "POSTINGS WRITTEN                4",
                          "CREDIT INTEREST                     70,00",
                          "DEBIT INTEREST                       0,00",
                          "WITHHOLDING TAX                     10,00",
                          "SOLIDARITY SURCHARGE                 0,55"], [line.rstrip() for line in r.protocol])

    # ---- what the old program does without saying so ----

    def test_c16_interest_is_cut_to_the_cent_not_rounded(self):
        r = run([acct("1000000001", "1000.00", exempt=NO_TAX)])
        self.assertEqual(D("1003.12"), r.account("1000000001").balance)     # 900 x 1.25 / 360 = 3.125

    def test_c17_an_interest_number_is_a_whole_number(self):
        r = run([acct("1000000001", "3203.30", exempt=NO_TAX)])
        # 3 203.30 x 90 / 100 = 2 882.97, kept as 2 882; 2 882 x 1.25 / 360 = 10.0069
        self.assertEqual(D("3213.30"), r.account("1000000001").balance)

    def test_c18_tax_and_surcharge_are_cut_to_the_cent(self):
        r = run([acct("1000000001", "12800.00", exempt="29.97")])
        # taxable 10.03: 25 % is 2.5075, kept as 2.50; 5.5 % of 2.50 is 0.1375, kept as 0.13
        self.assertEqual([("ZH", D("40.00")), ("KE", D("-2.50")), ("SO", D("-0.13"))], r.postings_of("1000000001"))

    def test_c19_a_name_with_an_umlaut_stays_thirty_bytes(self):
        r = run([acct("1000000001", "10000.00", name="MÜLLER, JÜRGEN", exempt=NO_TAX),
                 acct("1000000002", "10000.00", name="WEISS, ZOË", exempt=NO_TAX)])
        self.assertEqual(160, len(r.master))
        self.assertEqual("MÜLLER, JÜRGEN", r.account("1000000001").name)
        self.assertEqual(D("10031.25"), r.account("1000000002").balance)

    def test_c20_a_closing_date_of_all_nines_means_still_open(self):
        r = run([acct("1000000001", "10000.00", opened="19961002", closed="99999999", exempt=NO_TAX),
                 acct("1000000002", "10000.00", exempt=NO_TAX)])
        self.assertEqual(0, r.rc)
        self.assertEqual(D("10031.25"), r.account("1000000001").balance)
        self.assertEqual(D("10031.25"), r.account("1000000002").balance)

    def test_c21_a_value_date_of_31_june_counts_as_the_30th(self):
        r = run([acct("1000000001", "7200.00", exempt=NO_TAX)], [txn("1000000001", "20260631", "4800.00")])
        self.assertEqual(0, r.rc)
        self.assertEqual(D("12037.50"), r.account("1000000001").balance)    # 0 days, then 90 days on 12 000.00

    def test_c22_accounts_that_begin_with_a_letter_come_before_those_with_a_digit(self):
        r = run([acct("CPD0000001", "0.00", product="GIR"), acct("1000000001", "7200.00", exempt=NO_TAX)],
                [txn("1000000001", "20260815", "4800.00")])
        self.assertEqual(0, r.rc)
        self.assertEqual([], r.rejects)
        self.assertEqual(["CPD0000001", "1000000001"], [a.no for a in r.accounts])
        self.assertEqual(D("12030.00"), r.account("1000000001").balance)

    def test_c23_a_master_file_in_the_order_of_a_pc_is_out_of_sequence(self):
        r = run([acct("1000000001", "100.00"), acct("CPD0000001", "0.00", product="GIR")], as_given=True)
        self.assertEqual(12, r.rc)
        self.assertIn("ACCTIN OUT OF SEQUENCE AT CPD0000001", r.console)

    def test_c24_the_posting_number_has_four_digits_and_starts_again_after_9999(self):
        r = run([acct(str(2000000000 + i), "12800.00", exempt=NO_TAX) for i in range(10001)])
        self.assertEqual(10001 * 40, len(r.ledger))
        self.assertEqual(["9999", "0000", "0001"], [p.seq for p in r.postings[9998:]])
        self.assertEqual("POSTINGS WRITTEN           10.001", r.protocol[4].rstrip())

    def test_c25_days_before_the_last_closing_count_as_days(self):
        r = run([acct("1000000001", "7200.00", exempt=NO_TAX)], [txn("1000000001", "20260620", "4800.00")])
        # The number of days has no sign: 30.06. back to 20.06. is 10 days on 7 200.00, then 100 days on 12 000.00.
        # 720 + 12 000 = 12 720; 12 720 x 1.25 / 360 = 44.1666
        self.assertEqual(D("12044.16"), r.account("1000000001").balance)

    def test_c26_the_protocol_prints_a_negative_total_with_the_sign_behind(self):
        r = run([acct("1000000001", "-1200.00", product="GIR")])
        self.assertEqual("DEBIT INTEREST                      35,25-", r.protocol[6].rstrip())


class Reporter(unittest.TextTestResult):
    def addSuccess(self, test):
        super().addSuccess(test); print("  ok    ", test._testMethodName[5:].replace("_", " ", 1).replace("_", " "))
    def addFailure(self, test, err):
        super().addFailure(test, err); print("  FAILED", test._testMethodName[5:].replace("_", " ", 1).replace("_", " "))
    addError = addFailure


if __name__ == "__main__":
    names = unittest.TestLoader().getTestCaseNames(Contract)
    suite = unittest.TestLoader().loadTestsFromTestCase(Contract)
    result = unittest.TextTestRunner(resultclass=Reporter, verbosity=0, stream=open("/dev/null", "w")).run(suite)
    failed = sorted(t._testMethodName[5:8] for t, _ in result.failures + result.errors)
    if "-v" in sys.argv:
        for t, trace in result.failures + result.errors:
            print("\n" + t._testMethodName + "\n" + trace.strip().splitlines()[-1][:300])
    print(f"Checks run: {len(names)}, passed: {len(names) - len(failed)}, failed: {len(failed)} ({ENCODING} files)")
    json.dump({"run": len(names), "failed": failed}, open("result.json", "w"))
    sys.exit(1 if failed else 0)
