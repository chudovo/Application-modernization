"""The day of the change: the database has a history, and the application is released before the connector
runs."""
from datetime import date

import pytest

from conftest import PIPELINE, _world, order

pytestmark = pytest.mark.skipif(not PIPELINE, reason="the old application has no pipeline")


@pytest.fixture
def stage():
    yield _world
    _world.stop()


def history(shop):
    """Thirty orders of ten customers under the old application; five of them cancelled."""
    for i in range(30):
        o = shop.place_order(1 + i % 10, f"c{1 + i % 10}@example.com", "DE02120300000000202051",
                             "Hauptstr. 1, 10115 Berlin", [("A-100", 2, "12.50")], date(2026, 11, 1 + i % 28))
        if i % 6 == 0:
            shop.cancel_order(o)


def test_h01_starting_the_pipeline_repeats_nothing(stage):
    world = stage.start(history=history)
    state = "select (select count(*) from mail.queue where order_id <= 30)," \
            " (select sum(turnover_cents) from loyalty.accounts where customer_id > 0)"
    assert world.sql(state) == [(35, 25 * 2500)]
    world.settle()
    assert world.sql(state) == [(35, 25 * 2500)]


def test_h02_an_order_between_the_release_and_the_connector(stage):
    world = stage.start(connector=False)
    o = order(world, 77)
    world.start_connector()
    world.settle()
    assert world.shipment(o)["lines"] == [(1, "A-100", 2), (2, "B-200", 1)]
    assert world.mails(o) == ["confirmation"]
    assert world.turnover(77) == 4000
