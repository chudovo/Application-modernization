"""Checks that only make sense once there is a pipeline: what it delivers twice, what it carries,
what it may read, and what it keeps on the disk of the database server."""
import json

import pytest

from conftest import IBAN, PIPELINE, order

pytestmark = pytest.mark.skipif(not PIPELINE, reason="the old application has no pipeline")


def copies(world, order_id):
    keys = (json.dumps({"id": order_id}).replace(" ", ""), json.dumps(str(order_id)))
    return sum(1 for topic, key, value, _ in world.messages()
               if value is not None and key is not None and key.decode().replace(" ", "") in keys
               and not topic.endswith("order_lines"))


def test_p01_kafka_connect_is_killed_and_started_again(world, customer):
    """kill -9 between an event and the next time Kafka Connect stores how far it has read."""
    for attempt in range(6):
        c = customer + 200000 + attempt
        o = order(world, c)
        world.eventually(lambda: world.mails(o) and world.turnover(c))
        sent = copies(world, o)
        world.kill_connect()
        world.start_connect()
        world.settle()
        if copies(world, o) > sent:
            break
    else:
        pytest.fail("no event was delivered a second time in six attempts: nothing was tested")
    assert world.mails(o) == ["confirmation"]
    assert world.turnover(c) == 4000


def test_p02_the_iban_stays_in_the_database(world, customer):
    order(world, customer)
    world.settle()
    carrying = {topic for topic, key, value, _ in world.messages() if value and IBAN.encode() in value}
    assert not carrying


def test_p03_the_connector_reads_one_table(world):
    config = world.connector_config()
    role = config["database.user"]
    assert world.sql("select rolsuper from pg_roles where rolname = %s", (role,)) == [(False,)]
    assert world.sql("select has_table_privilege(%s, 'shop.orders', 'select')", (role,)) == [(False,)]
    assert world.sql("select puballtables from pg_publication") == [(False,)]


def test_p04_a_quiet_hour_for_orders_does_not_fill_the_disk(world):
    """Nobody orders, and the application writes 40 MB into its audit log. The slot of the connector has to
    let go of that write-ahead log."""
    world.settle()
    for _ in range(4):
        world.sql("insert into shop.audit_log (entry) select repeat(md5(random()::text), 30) from generate_series(1, 10000)")

    def retained():
        return world.sql("select pg_wal_lsn_diff(pg_current_wal_lsn(), restart_lsn) from pg_replication_slots")[0][0]

    assert retained() > 30_000_000
    try:
        world.eventually(lambda: retained() < 16_000_000, 45)
    except AssertionError:
        pytest.fail(f"the slot still holds {retained() / 1_000_000:.0f} MB of write-ahead log after 45 s")
