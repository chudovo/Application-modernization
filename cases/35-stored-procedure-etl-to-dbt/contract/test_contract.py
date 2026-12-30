"""What controlling, the stores and operations find in the morning. Every version of the nightly job has to pass.

A check delivers the export of a night into the staging table, lets the job run, and reads the warehouse. The
nights lie in November 2026; `night(day)` is the job that runs in the night after `day`.
"""
from datetime import date, timedelta

import pytest

from data import Tills

MON = date(2026, 11, 2)
day = lambda n: MON + timedelta(days=n)


def run_nights(warehouse, tills, days):
    results = []
    for d in days:
        tills.deliver(warehouse, d)
        results.append(warehouse.night(d))
    return results


def assert_warehouse(warehouse, tills, days, skip=()):
    expected = tills.expected_fact(days, skip)
    in_days = "sold_on = ANY(%s::date[])"
    assert warehouse.fact(in_days, [str(d) for d in days]) == expected
    assert warehouse.daily("day = ANY(%s::date[])", [str(d) for d in days]) == tills.daily(expected)


# quiet nights ---------------------------------------------------------------------------------------------------
@pytest.fixture(scope="module")
def week(warehouse):
    """Six quiet nights. The export of the sixth no longer holds the first three days."""
    warehouse.reset()
    tills = Tills()
    results = []
    for n in range(6):
        tills.day(day(n))
        results += run_nights(warehouse, tills, [day(n)])
        if n == 0:
            first_morning = (warehouse.fact(), warehouse.daily())
        if n == 1:
            results += run_nights(warehouse, tills, [day(n)])  # the second night is started twice
            second_morning = (warehouse.fact(), warehouse.daily())
    return tills, results, first_morning, second_morning


def test_c01_after_a_quiet_night_every_line_is_in_the_warehouse_and_the_daily_revenue_adds_up(week):
    tills, results, (fact, daily), _ = week
    assert results[0].ok, results[0].output
    expected = tills.expected_fact([day(0)])
    assert fact == expected
    assert daily == tills.daily(expected)


def test_c02_a_night_started_twice_loads_nothing_twice(week):
    tills, results, _, (fact, daily) = week
    assert results[2].ok, results[2].output
    expected = tills.expected_fact([day(0), day(1)])
    assert fact == expected
    assert daily == tills.daily(expected)


def test_c03_days_the_export_no_longer_holds_stay_in_the_warehouse(warehouse, week):
    tills, results, _, _ = week
    assert all(r.ok for r in results)
    assert_warehouse(warehouse, tills, [day(n) for n in range(6)])


# what stores do with a day after it is over ----------------------------------------------------------------------
@pytest.fixture(scope="module")
def afterthoughts(warehouse):
    """Store 03 delivers Monday on Wednesday. Store 01 corrects a line of Tuesday and cancels another."""
    warehouse.reset()
    tills = Tills()
    tills.day(day(0), stores=("01", "02", "04"))
    run_nights(warehouse, tills, [day(0)])
    tills.day(day(1))
    run_nights(warehouse, tills, [day(1)])
    tills.day(day(2))
    late = tills.sell(day(0), "03")
    corrected = tills.lines[f"{day(1):%Y%m%d}-01-0002"]
    corrected["gross"] = "1,00"
    cancelled = f"{day(1):%Y%m%d}-01-0003"
    del tills.lines[cancelled]
    results = run_nights(warehouse, tills, [day(2)])
    return tills, results, late, corrected, cancelled


def test_c04_lines_a_store_delivers_two_days_late_are_in_the_warehouse_under_their_day(warehouse, afterthoughts):
    tills, _, late, _, _ = afterthoughts
    ids = [line["line_id"] for line in late]
    assert [row["line_id"] for row in warehouse.fact("line_id = ANY(%s)", ids)] == ids
    assert warehouse.daily("day = %s", str(day(0))) == tills.daily(tills.expected_fact([day(0)]))


def test_c05_a_corrected_line_is_in_the_warehouse_with_the_new_amount(warehouse, afterthoughts):
    tills, _, _, corrected, _ = afterthoughts
    assert warehouse.fact("line_id = %s", corrected["line_id"]) == [tills.expected(corrected)]
    assert warehouse.daily("day = %s", str(day(1))) == tills.daily(tills.expected_fact([day(1)]))


def test_c06_a_cancelled_line_is_gone(warehouse, afterthoughts):
    _, _, _, _, cancelled = afterthoughts
    assert warehouse.fact("line_id = %s", cancelled) == []


# lines the loop decided one by one -----------------------------------------------------------------------------
@pytest.fixture(scope="module")
def odd_lines(warehouse):
    """One line with a letter O in the amount, three lines of an article nobody has entered yet."""
    warehouse.reset()
    tills = Tills()
    tills.day(day(0))
    unreadable = tills.lines[f"{day(0):%Y%m%d}-02-0004"]
    unreadable["gross"] = "12,5O"
    unknown = tills.sell(day(0), "03", count=3, first=50, article="A999")
    results = run_nights(warehouse, tills, [day(0)])
    return tills, results, unreadable, unknown


def test_c07_a_line_that_cannot_be_read_does_not_keep_the_others_out(warehouse, odd_lines):
    tills, results, unreadable, _ = odd_lines
    assert results[0].ok, results[0].output
    assert_warehouse(warehouse, tills, [day(0)], skip=[unreadable["line_id"]])


def test_c08_a_line_that_cannot_be_read_is_in_the_rejects_with_the_reason(warehouse, odd_lines):
    _, _, unreadable, _ = odd_lines
    assert warehouse.rejects(day(0)) == {unreadable["line_id"]: 'invalid input syntax for type numeric: "12.5O"'}


def test_c09_lines_of_an_unknown_article_are_booked_as_sonstige_at_19_percent(warehouse, odd_lines):
    tills, _, _, unknown = odd_lines
    rows = warehouse.fact("article = 'A999'")
    assert rows == [tills.expected(line) for line in unknown]
    assert {(row["article_group"], str(row["vat_rate"])) for row in rows} == {("SONSTIGE", "19.0")}


# the list of stores ---------------------------------------------------------------------------------------------
@pytest.fixture(scope="module")
def store_listed_twice(warehouse):
    """Store 04 moved to another region in October. Somebody added a row; the old one is still there."""
    warehouse.reset()
    tills = Tills()
    tills.regions.append(("04", "Sued", date(2026, 10, 1)))
    tills.day(day(0))
    results = run_nights(warehouse, tills, [day(0)])
    return tills, results


def test_c10_the_lines_of_a_store_that_is_listed_twice_are_counted_once(warehouse, store_listed_twice):
    tills, results = store_listed_twice
    assert results[0].ok, results[0].output
    expected = [line["line_id"] for line in tills.export(day(0))]
    assert [row["line_id"] for row in warehouse.fact()] == sorted(expected)
    assert sum(cell["lines"] for cell in warehouse.daily().values()) == len(expected)


@pytest.fixture(scope="module")
def store_not_listed(warehouse):
    """A quiet Monday. On Tuesday store 05 opens, and nobody has entered it in the list of stores."""
    warehouse.reset()
    tills = Tills()
    tills.day(day(0))
    run_nights(warehouse, tills, [day(0)])
    monday = (warehouse.fact(), warehouse.daily())
    tills.day(day(1))
    tills.sell(day(1), "05")
    results = run_nights(warehouse, tills, [day(1)])
    return tills, results, monday


def test_c11_revenue_of_a_store_without_a_region_stops_the_night(store_not_listed):
    _, results, _ = store_not_listed
    assert not results[0].ok


def test_c12_and_the_warehouse_is_as_it_was_the_morning_before(warehouse, store_not_listed):
    _, _, monday = store_not_listed
    assert (warehouse.fact(), warehouse.daily()) == monday


def test_c13_a_line_older_than_three_days_keeps_the_region_it_was_booked_under(warehouse):
    """Store 04 is moved to another region on Saturday, by changing its row in the list of stores."""
    warehouse.reset()
    tills = Tills()
    for n in range(6):
        tills.day(day(n))
        run_nights(warehouse, tills, [day(n)])
    tills.regions = [(store, "Sued" if store == "04" else region, since) for store, region, since in tills.regions]
    tills.day(day(6))
    assert run_nights(warehouse, tills, [day(6)])[0].ok
    regions = lambda d: {row["region"] for row in warehouse.fact("store = '04' AND sold_on = %s", str(d))}
    assert regions(day(0)) == {"West"} and regions(day(3)) == {"West"}
    assert regions(day(6)) == {"Sued"}


# the people who read ----------------------------------------------------------------------------------------------
@pytest.fixture(scope="module")
def two_nights(warehouse):
    warehouse.reset()
    tills = Tills()
    for n in range(2):
        tills.day(day(n))
        run_nights(warehouse, tills, [day(n)])
    return tills


def test_c14_controlling_can_read_the_daily_revenue_the_morning_after(warehouse, two_nights):
    from warehouse import READER
    tills = two_nights
    assert warehouse.daily(url=READER) == tills.daily(tills.expected_fact())


def test_c15_the_view_controlling_made_for_itself_still_answers(warehouse, two_nights):
    from warehouse import READER
    tills = two_nights
    expected = {}
    for (_, region), cell in tills.daily(tills.expected_fact()).items():
        expected[region] = expected.get(region, 0) + cell["gross"]
    assert dict(warehouse.sql("SELECT region, gross FROM reporting.month_revenue WHERE month = '2026-11-01'", url=READER)) == expected


# a night that does not end ------------------------------------------------------------------------------------------
def test_c16_after_a_night_that_was_cut_off_the_next_start_puts_everything_right(warehouse):
    warehouse.reset()
    tills = Tills()
    tills.day(day(0))
    run_nights(warehouse, tills, [day(0)])
    tills.day(day(1))
    tills.deliver(warehouse, day(1))
    warehouse.night_cut_off(day(1), "dwh.agg_daily_revenue")
    assert warehouse.night(day(1)).ok
    assert_warehouse(warehouse, tills, [day(0), day(1)])
