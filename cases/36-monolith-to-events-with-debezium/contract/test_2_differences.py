"""Three things the old application does that the finished version does not. The old application passes all
three, the finished version fails them, and the build expects exactly that."""
import pytest

from conftest import order


def test_d01_the_shipment_is_there_when_the_order_is(world, customer):
    o = order(world, customer)
    assert world.shipment(o) is not None


def test_d02_an_order_deleted_by_hand_takes_its_shipment_along(world, customer):
    o = order(world, customer)
    world.settle()
    assert world.shipment(o) is not None
    # somebody with psql removes a test order
    world.sql("delete from shop.orders where id = %s", (o,))
    world.settle()
    assert world.shipment(o) is None


def test_d03_an_order_shipping_does_not_take_is_refused_at_the_desk(world, customer):
    with pytest.raises(Exception, match="no postcode"):
        order(world, customer, address="Postfach 12, Berlin")
    assert world.sql("select count(*) from shop.orders where customer_id = %s", (customer,)) == [(0,)]
    assert world.sql("select count(*) from mail.queue where recipient = %s", (f"c{customer}@example.com",)) == [(0,)]
