"""Three things the old job did and the finished version does differently, on purpose. Each check describes the
old behaviour: the procedure passes, the finished version fails, and the build expects exactly that."""
from datetime import date

from data import Tills
from test_contract import day, run_nights


def test_d01_a_store_listed_twice_is_booked_under_the_row_the_database_returns_first(warehouse):
    warehouse.reset()
    tills = Tills()
    tills.regions.append(("04", "Sued", date(2026, 10, 1)))
    tills.day(day(0))
    run_nights(warehouse, tills, [day(0)])
    assert {row["region"] for row in warehouse.fact("store = '04'")} == {"West"}


def test_d02_a_night_that_is_cut_off_before_the_daily_revenue_leaves_no_line_behind(warehouse):
    warehouse.reset()
    tills = Tills()
    tills.day(day(0))
    run_nights(warehouse, tills, [day(0)])
    tills.day(day(1))
    tills.deliver(warehouse, day(1))
    warehouse.night_cut_off(day(1), "dwh.agg_daily_revenue")
    assert warehouse.fact("sold_on = %s", str(day(1))) == []
    assert warehouse.daily("day = %s", str(day(1))) == {}


def test_d03_a_line_number_that_comes_twice_is_loaded_once_and_the_night_goes_on(warehouse):
    warehouse.reset()
    tills = Tills()
    tills.day(day(0))
    export = tills.export(day(0))
    again = dict(export[0], gross="0,01")
    warehouse.master_data(tills.articles, tills.regions)
    warehouse.deliver(export + [again])
    result = warehouse.night(day(0))
    assert result.ok, result.output
    assert warehouse.fact() == tills.expected_fact([day(0)])
    assert list(warehouse.rejects(day(0))) == [again["line_id"]]
