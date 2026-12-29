"""Two things the old installation does and the finished one does not, on purpose. The old version passes both
checks; the finished version is expected to fail exactly these two."""
import os
import time
from datetime import date

import pytest

from data import OPERATIONS, day_before, deliver, export_name, report_csv, totals


@pytest.fixture(scope="module")
def slow_transfer(host):
    """The transfer of the exports takes forty minutes this night instead of two."""
    night = date(2026, 12, 18)
    day = day_before(night)
    host.etl.reset()
    deliver(host.etl, day)
    host.etl.write(".hold", "")

    def first_export_is_there():
        while not os.path.exists(host.etl.path("work/" + export_name("01", day))):
            time.sleep(0.1)

    host.night(night, slow={"fetch": first_export_is_there}, arrivals=[("01:40", host.release)])
    return day, host.etl.state()


def test_d01_a_slow_transfer_leaves_stores_out_of_the_report_and_nobody_is_told(slow_transfer):
    day, state = slow_transfer
    assert state.reports.get(f"daily-{day}.csv") == report_csv(totals(day, stores=("01",)))
    assert state.mails_to(OPERATIONS) == []


@pytest.fixture(scope="module")
def broken_export(host):
    night = date(2026, 12, 21)
    host.etl.reset()
    deliver(host.etl, day_before(night), cut=("02",))
    host.night(night)
    return day_before(night), host.etl.state()


def test_d02_after_an_export_that_cannot_be_read_the_stores_behind_it_are_not_loaded(broken_export):
    day, state = broken_export
    assert state.receipts(str(day), "03") == []
    assert state.reports.get(f"daily-{day}.csv") == report_csv(totals(day, stores=("01",)))
