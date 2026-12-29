import json
import os
import sys

import pytest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "harness"))
import hosts  # noqa: E402

VERSION = os.environ.get("CASE34_VERSION", "before")
# c: the contract, for every version. p: what cron never offered, for the Airflow versions.
# d: differences decided on purpose, for the old and the finished version. h: the first hour, for first-hour/.
GROUPS = {"before": "cd", "first-port": "cp", "after": "cpd", "first-hour": "h", "real-cron": "r"}[VERSION]
outcome = {}


def check_id(item_name):
    return item_name.split("_")[1]


def pytest_collection_modifyitems(config, items):
    keep = [item for item in items if check_id(item.name)[0] in GROUPS]
    config.hook.pytest_deselected(items=[item for item in items if item not in keep])
    items[:] = keep


def pytest_runtest_logreport(report):
    name = check_id(report.nodeid.split("::")[-1])
    if report.failed:
        outcome[name] = "failed"
    elif report.when == "call":
        outcome.setdefault(name, "passed")


def pytest_sessionfinish(session):
    result = {"version": VERSION, "checks": len(outcome),
              "failed": sorted(name for name, state in outcome.items() if state == "failed")}
    with open(os.path.join(os.path.dirname(os.path.abspath(__file__)), "result.json"), "w") as f:
        json.dump(result, f, indent=1)


@pytest.fixture(scope="session")
def host():
    if VERSION == "real-cron":
        yield None
        return
    machine = hosts.host(VERSION)
    try:
        machine.start()
        yield machine
    finally:
        machine.stop()
