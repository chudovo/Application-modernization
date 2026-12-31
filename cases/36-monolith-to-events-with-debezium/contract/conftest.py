import itertools
import json
import os
import sys
from datetime import date
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
from harness.world import World  # noqa: E402

VERSION = os.environ["CASE36_VERSION"]
PIPELINE = VERSION != "before"
IBAN = "DE02120300000000202051"
LINES = [("A-100", 2, "12.50"), ("B-200", 1, "15.00")]  # 40.00
DAY = date(2027, 3, 1)

_world = World(VERSION)
_customers = itertools.count(1000)


@pytest.fixture(scope="module")
def world():
    """One fresh database and pipeline per file of checks."""
    _world.start()
    yield _world
    _world.stop()


@pytest.fixture
def customer():
    return next(_customers)


def order(world, customer, lines=LINES, address="Hauptstr. 1, 10115 Berlin", instructions="", deliver_on=DAY):
    return world.shop.place_order(customer, f"c{customer}@example.com", IBAN, address, lines, deliver_on, instructions)


results = {}


def pytest_runtest_logreport(report):
    name = report.nodeid.split("::")[-1].split("_")[1]
    if report.when == "call":
        results[name] = report.outcome
    elif report.outcome == "failed":
        results[name] = "failed"


def pytest_sessionfinish(session):
    ran = {k: v for k, v in results.items() if v != "skipped"}
    out = {"version": VERSION, "checks": len(ran), "failed": sorted(k for k, v in ran.items() if v == "failed")}
    (Path(__file__).parent / "result.json").write_text(json.dumps(out))
