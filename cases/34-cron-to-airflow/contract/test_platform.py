"""What the old machine never did to a job, and Airflow offers on the first day: a night is run again, and
nights that were missed are run later. Against the Airflow versions only."""
from datetime import date, datetime, timezone

import pytest

from data import day_before, deliver, export_name, export_text, keys, report_csv, totals

UTC = timezone.utc


@pytest.fixture(scope="module")
def night_cleared_three_days_later(host):
    """The export of store 02 was broken. Three days later somebody repairs the file and clears the runs."""
    night = date(2026, 12, 10)
    day = day_before(night)
    host.etl.reset()
    deliver(host.etl, day, cut=("02",))
    host.night(night)
    host.etl.write("work/" + export_name("02", day), export_text("02", day))
    host.rerun(night, at=datetime(2026, 12, 13, 9, 0, tzinfo=UTC))
    return day, host.etl.state()


def test_p01_a_night_that_is_run_again_works_on_its_own_day(night_cleared_three_days_later):
    day, state = night_cleared_three_days_later
    for store in ("01", "02", "03"):
        assert state.receipts(str(day), store) == keys(store, day)
    assert state.reports.get(f"daily-{day}.csv") == report_csv(totals(day))


@pytest.fixture(scope="module")
def two_nights_missed(host):
    """Airflow was down for two nights. The exports are there; somebody asks for a backfill."""
    first, last = date(2026, 12, 15), date(2026, 12, 16)
    host.etl.reset()
    deliver(host.etl, day_before(first))
    deliver(host.etl, day_before(last))
    host.backfill(first, last, at=datetime(2026, 12, 17, 8, 0, tzinfo=UTC))
    return day_before(first), day_before(last), host.etl.state()


def test_p02_a_backfill_loads_every_missed_day_once(two_nights_missed):
    first, last, state = two_nights_missed
    for day in (first, last):
        for store in ("01", "02", "03"):
            assert state.receipts(str(day), store) == keys(store, day)
        assert state.reports.get(f"daily-{day}.csv") == report_csv(totals(day))
