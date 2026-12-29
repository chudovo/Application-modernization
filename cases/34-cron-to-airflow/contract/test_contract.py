"""The contract of the nightly sales jobs. Every scenario delivers till exports to an empty installation, lets a
night pass and looks at what other people and jobs find in the morning: the tables, the report file, the mail.
The checks do not know whether cron or Airflow ran the night.

    CASE34_VERSION=before python3 -m pytest contract
"""
from datetime import date, datetime, timezone

import pytest

from data import (MANAGEMENT, OPERATIONS, day_before, deliver, export_name, export_text, keys, receipts, report_csv,
                  report_text, totals)

UTC = timezone.utc


# ---- an ordinary night ----

@pytest.fixture(scope="module")
def quiet(host):
    """Three exports of yesterday, and one store that has already sent today's."""
    night = date(2026, 12, 2)
    host.etl.reset()
    deliver(host.etl, day_before(night))
    deliver(host.etl, night, stores=("01",))
    host.night(night)
    return day_before(night), night, host.etl.state()


def test_c01_every_receipt_of_yesterday_is_in_the_table_once(quiet):
    day, _, state = quiet
    for store in ("01", "02", "03"):
        assert state.receipts(str(day), store) == keys(store, day)
    assert len(state.sales) == 4 + 5 + 6


def test_c02_the_totals_of_the_day_are_right(quiet):
    day, _, state = quiet
    assert state.daily == {(str(day), store): total for store, total in totals(day).items()}


def test_c03_the_report_file_for_accounting(quiet):
    day, _, state = quiet
    assert state.reports == {f"daily-{day}.csv": report_csv(totals(day))}


def test_c04_management_gets_the_report_as_a_mail(quiet):
    day, _, state = quiet
    mails = state.mails_to(MANAGEMENT)
    assert len(mails) == 1
    assert mails[0].body.strip() == report_text(day, totals(day))


def test_c05_nobody_else_gets_a_mail_on_a_quiet_night(quiet):
    _, _, state = quiet
    assert [mail.to for mail in state.mails if MANAGEMENT not in mail.to] == []


def test_c06_the_exports_of_yesterday_are_archived_and_todays_is_left_alone(quiet):
    day, night, state = quiet
    assert state.files == {"incoming": [export_name("01", night)], "work": [],
                           "archive": [export_name(store, day) for store in ("01", "02", "03")]}


# ---- the clock ----

def test_c07_the_night_starts_at_one_in_the_morning_german_time_in_winter(host):
    assert host.start_of_night(date(2026, 12, 2)) == datetime(2026, 12, 2, 0, 0, tzinfo=UTC)


def test_c08_and_in_summer_and_in_the_nights_the_clocks_change(host):
    assert host.start_of_night(date(2027, 7, 1)) == datetime(2027, 6, 30, 23, 0, tzinfo=UTC)
    assert host.start_of_night(date(2026, 10, 25)) == datetime(2026, 10, 24, 23, 0, tzinfo=UTC)
    assert host.start_of_night(date(2027, 3, 28)) == datetime(2027, 3, 28, 0, 0, tzinfo=UTC)


# ---- a store has not sent its export ----

@pytest.fixture(scope="module")
def one_store_missing(host):
    night = date(2026, 12, 3)
    host.etl.reset()
    deliver(host.etl, day_before(night), stores=("01", "02"))
    host.night(night)
    return day_before(night), host.etl.state()


def test_c09_the_report_goes_out_with_the_stores_that_did_send(one_store_missing):
    day, state = one_store_missing
    assert state.reports.get(f"daily-{day}.csv") == report_csv(totals(day, stores=("01", "02")))


def test_c10_operations_are_told_which_export_is_missing(one_store_missing):
    day, state = one_store_missing
    assert any("fehlt: " + export_name("03", day) in mail.body for mail in state.mails_to(OPERATIONS))


# ---- an export that cannot be read ----

@pytest.fixture(scope="module")
def broken_export(host):
    """The export of store 02 ends in the middle of its third receipt, and stays that way. Then one more night."""
    night, next_night = date(2026, 12, 4), date(2026, 12, 5)
    host.etl.reset()
    deliver(host.etl, day_before(night), cut=("02",))
    host.night(night)
    first = host.etl.state()
    deliver(host.etl, day_before(next_night))
    host.night(next_night)
    return day_before(night), first, day_before(next_night), host.etl.state()


def test_c11_the_store_before_it_is_in_the_table_once(broken_export):
    day, state, _, _ = broken_export
    assert state.receipts(str(day), "01") == keys("01", day)


def test_c12_operations_are_told_the_file_and_the_line(broken_export):
    day, state, _, _ = broken_export
    assert any(export_name("02", day) + ", Zeile 4" in mail.body for mail in state.mails_to(OPERATIONS))


def test_c13_the_report_still_goes_out(broken_export):
    day, state, _, _ = broken_export
    count, revenue = totals(day)["01"]
    report = state.reports.get(f"daily-{day}.csv", "")
    assert report_csv({"01": (count, revenue)}).splitlines()[1] in report.splitlines()
    assert len(state.mails_to(MANAGEMENT)) == 1


def test_c14_the_night_after_is_an_ordinary_night(broken_export):
    _, _, day, state = broken_export
    for store in ("01", "02", "03"):
        assert state.receipts(str(day), store) == keys(store, day)
    assert state.reports.get(f"daily-{day}.csv") == report_csv(totals(day))


# ---- an export that is still being uploaded ----

@pytest.fixture(scope="module")
def upload_in_progress(host):
    """At half past one the export of store 02 is not complete. A minute later it is."""
    night = date(2026, 12, 8)
    day = day_before(night)
    host.etl.reset()
    deliver(host.etl, day, cut=("02",))
    complete = lambda: host.etl.write("work/" + export_name("02", day), export_text("02", day))
    host.night(night, on_failure={"load": complete})
    return day, host.etl.state()


def test_c15_the_revenue_of_the_store_before_it_is_counted_once(upload_in_progress):
    day, state = upload_in_progress
    count, revenue = totals(day)["01"]
    assert state.revenue(str(day), "01") == revenue
    assert report_csv({"01": (count, revenue)}).splitlines()[1] in state.reports.get(f"daily-{day}.csv", "").splitlines()


# ---- a correction in the early morning ----

@pytest.fixture(scope="module")
def late_correction(host):
    """Ten past four: store 02 cancels its second receipt."""
    night = date(2026, 12, 9)
    day = day_before(night)
    receipt = receipts("02", day)[1][0]
    host.etl.reset()
    deliver(host.etl, day)
    arrive = lambda: host.etl.write(f"incoming/corrections-02-{day:%Y%m%d}.csv", f"receipt;amount\n{receipt};0,00\n")
    host.night(night, arrivals=[("04:10", arrive)])
    return day, receipt, host.etl.state()


def test_c16_a_correction_sent_before_five_is_in_the_report(late_correction):
    day, receipt, state = late_correction
    assert state.reports.get(f"daily-{day}.csv") == report_csv(totals(day, corrected={("02", receipt): 0}))
