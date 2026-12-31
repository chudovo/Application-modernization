"""What the application does today, seen from shipping, loyalty and mail. Every version has to pass these.

A check calls the shop, waits until all three parts have handled everything written so far (under the old
application that is at once), and reads their tables.
"""
import hashlib
from datetime import date

import pytest

from conftest import DAY, order


def test_c01_an_order_gets_a_shipment_with_its_lines(world, customer):
    o = order(world, customer, instructions="Ring twice")
    world.settle()
    assert world.shipment(o) == dict(
        status="open", address="Hauptstr. 1, 10115 Berlin", instructions="Ring twice", deliver_on=DAY,
        lines=[(1, "A-100", 2), (2, "B-200", 1)],
    )


def test_c02_an_order_is_booked_and_confirmed_once(world, customer):
    o = order(world, customer)
    world.settle()
    assert world.turnover(customer) == 4000
    assert world.mails(o) == ["confirmation"]


def test_c03_an_order_of_19_99_is_booked_as_1999_cents(world, customer):
    order(world, customer, lines=[("C-300", 1, "19.99")])
    world.settle()
    assert world.turnover(customer) == 1999


def test_c04_a_cancelled_order(world, customer):
    o = order(world, customer)
    assert world.shop.cancel_order(o)
    world.settle()
    assert world.shipment(o)["status"] == "cancelled"
    assert world.turnover(customer) == 0
    assert world.mails(o) == ["confirmation", "cancellation"]


def test_c05_a_new_address_reaches_the_shipment_and_nobody_else(world, customer):
    o = order(world, customer)
    world.shop.change_address(o, "Nebenstr. 2, 20095 Hamburg")
    world.settle()
    assert world.shipment(o)["address"] == "Nebenstr. 2, 20095 Hamburg"
    assert world.turnover(customer) == 4000
    assert world.mails(o) == ["confirmation"]


def test_c06_a_new_address_leaves_long_instructions_alone(world, customer):
    # three kilobytes for the driver: gate codes, a description of the yard, who to call
    instructions = "".join(hashlib.md5(str(i).encode()).hexdigest() for i in range(100))
    o = order(world, customer, instructions=instructions)
    world.shop.change_address(o, "Nebenstr. 2, 20095 Hamburg")
    world.settle()
    shipment = world.shipment(o)
    assert shipment["address"] == "Nebenstr. 2, 20095 Hamburg"
    assert shipment["instructions"] == instructions


def test_c07_a_remark_on_a_cancelled_order_interests_nobody(world, customer):
    o = order(world, customer)
    world.shop.cancel_order(o)
    world.shop.add_remark(o, "Customer called, wants a refund by Friday")
    world.settle()
    assert world.mails(o) == ["confirmation", "cancellation"]
    assert world.turnover(customer) == 0


def test_c08_the_archive_job_interests_nobody(world, customer):
    old = [order(world, customer, deliver_on=date(2020, 1, day)) for day in range(1, 6)]
    world.shop.cancel_order(old[1])
    world.shop.cancel_order(old[3])
    world.settle()
    assert world.shop.archive(date(2021, 1, 1)) == 5
    world.settle()
    assert [world.mails(o) for o in old] == [
        ["confirmation"], ["confirmation", "cancellation"], ["confirmation"], ["confirmation", "cancellation"],
        ["confirmation"],
    ]
    assert world.turnover(customer) == 3 * 4000


def test_c09_an_order_that_is_rolled_back_never_happened(world, customer):
    with pytest.raises(Exception):
        order(world, customer, lines=[("A-100", 1, "12.50"), ("B-200", 0, "15.00")])
    world.settle()
    assert world.turnover(customer) is None
    assert world.sql("select count(*) from mail.queue where recipient = %s", (f"c{customer}@example.com",)) == [(0,)]


def test_c10_the_last_of_two_addresses_wins(world, customer):
    o = order(world, customer)
    world.shop.change_address(o, "Nebenstr. 2, 20095 Hamburg")
    world.shop.change_address(o, "Dritte Str. 3, 80331 Muenchen")
    world.settle()
    assert world.shipment(o)["address"] == "Dritte Str. 3, 80331 Muenchen"


def test_c11_an_order_cancelled_at_once(world, customer):
    o = order(world, customer, lines=[("C-300", 3, "19.99")])
    world.shop.cancel_order(o)
    world.settle()
    assert world.shipment(o)["status"] == "cancelled"
    assert world.turnover(customer) == 0
    assert world.mails(o) == ["confirmation", "cancellation"]


def test_c12_two_orders_of_one_customer(world, customer):
    order(world, customer, lines=[("A-100", 1, "12.50")])
    order(world, customer, lines=[("D-400", 1, "7.25")])
    world.settle()
    assert world.turnover(customer) == 1975


def test_c13_an_order_shipping_does_not_take_holds_up_nobody(world, customer):
    # No postcode. The old application refuses the order at the desk. Whatever a version does with it,
    # the thirty orders after it have to get their shipments.
    try:
        order(world, customer, address="Postfach 12, Berlin")
    except Exception:
        pass
    later = [order(world, customer + 100000 + i) for i in range(30)]

    def waiting():
        return [o for o in later if not (world.shipment(o) and world.shipment(o)["address"] and world.shipment(o)["lines"])]

    try:
        world.eventually(lambda: not waiting())
    except AssertionError:
        pytest.fail(f"{len(waiting())} of 30 later orders have no shipment after 20 s")
