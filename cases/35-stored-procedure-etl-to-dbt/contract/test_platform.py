"""What dbt offers and the procedure never did, and the night the job is changed. For the dbt versions."""
from data import Tills
from test_contract import assert_warehouse, day, run_nights


def week_then_full_refresh(warehouse):
    warehouse.reset()
    tills = Tills()
    for n in range(6):
        tills.day(day(n))
        run_nights(warehouse, tills, [day(n)])
    return tills, warehouse.night(day(5), extra=["--full-refresh"])


def test_p01_a_full_refresh_does_not_cost_the_days_the_export_no_longer_holds(warehouse):
    tills, _ = week_then_full_refresh(warehouse)
    assert_warehouse(warehouse, tills, [day(n) for n in range(6)])


def test_p02_after_a_full_refresh_controlling_still_reads_its_table_and_its_view(warehouse):
    from warehouse import READER
    week_then_full_refresh(warehouse)
    assert warehouse.sql("SELECT count(*) FROM dwh.agg_daily_revenue", url=READER)[0][0] > 0
    assert warehouse.sql("SELECT count(*) FROM reporting.month_revenue", url=READER)[0][0] > 0


def test_p03_a_model_that_fails_after_it_has_deleted_three_days_leaves_them_in_the_table(warehouse):
    """Tuesday is run a second time, and this time the table refuses every line. (Under the procedure the same
    night ends well: its exception handler takes a refused line for an unreadable one.)"""
    warehouse.reset()
    tills = Tills()
    for n in range(2):
        tills.day(day(n))
        run_nights(warehouse, tills, [day(n)])
    warehouse.sql("ALTER TABLE dwh.fact_sales ADD CONSTRAINT refuses_everything CHECK (qty < 0) NOT VALID")
    tills.lines[f"{day(1):%Y%m%d}-01-0002"]["gross"] = "1,00"
    tills.deliver(warehouse, day(1))
    warehouse.night(day(1))
    tills.lines[f"{day(1):%Y%m%d}-01-0002"]["gross"] = Tills().sell(day(1), "01")[1]["gross"]
    assert_warehouse(warehouse, tills, [day(0), day(1)])


def cutover(warehouse):
    """Five nights under the procedure. The sixth is the first one under dbt."""
    warehouse.reset()
    tills = Tills()
    for n in range(5):
        tills.day(day(n))
        tills.deliver(warehouse, day(n))
        assert warehouse.night(day(n), version="before").ok
    tables = "SELECT relname, oid, relfilenode FROM pg_class WHERE relname IN ('fact_sales', 'agg_daily_revenue', 'rejects') ORDER BY 1"
    before = warehouse.sql(tables)
    tills.day(day(5))
    result = run_nights(warehouse, tills, [day(5)])[0]
    return tills, result, before, warehouse.sql(tables)


def test_h01_the_first_night_under_dbt_continues_the_tables_the_procedure_has_filled(warehouse):
    tills, result, _, _ = cutover(warehouse)
    assert result.ok, result.output
    assert_warehouse(warehouse, tills, [day(n) for n in range(6)])


def test_h02_and_they_are_the_same_tables_not_new_ones_under_the_old_names(warehouse):
    _, _, before, after = cutover(warehouse)
    assert after == before
