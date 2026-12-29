#!/usr/bin/env python3
"""Plays three nights of the contract once more and prints what the README quotes: how often a script ran, how
the scheduler judged the night, what is in the table and who got a mail.   facts.py before|first-port|after"""
import json
import os
import sys
import time
from datetime import date

here = os.path.dirname(os.path.abspath(__file__))
sys.path[:0] = [os.path.join(here, "..", "harness"), os.path.join(here, "..", "contract")]
import hosts  # noqa: E402
from data import MANAGEMENT, OPERATIONS, day_before, deliver, export_name, export_text, totals  # noqa: E402

machine = hosts.host(sys.argv[1])
facts = {"version": sys.argv[1]}


def judged(night):
    """How Airflow shows the night: the state of every run, and the attempts of every task."""
    if not hasattr(machine, "runs"):
        return "cron keeps no record"
    answer = {}
    for dag_id in machine.dag_ids:
        for run in machine.runs(dag_id):
            if run["dag_run_id"] == f"night-{night}":
                tasks = machine.task_instances(dag_id, run["dag_run_id"])
                answer[dag_id] = {"run": run["state"], "tasks": {
                    task["task_id"]: f"{task['state']}, attempts: {task['try_number']}"
                    for task in sorted(tasks, key=lambda task: task["start_date"] or "")}}
    return answer


def play(name, night, cut=(), stores=("01", "02", "03"), repair=False):
    day = day_before(night)
    machine.etl.reset()
    deliver(machine.etl, day, stores=stores, cut=cut)
    fix = lambda: machine.etl.write("work/" + export_name("02", day), export_text("02", day))
    began = time.time()
    machine.night(night, on_failure={"load": fix} if repair else None)
    state = machine.etl.state()
    facts[name] = {
        "seconds": round(time.time() - began, 1),
        "judged": judged(night),
        "rows of store 01, expected %d" % totals(day)["01"][0]: len(state.receipts(str(day), "01")),
        "revenue of store 01 in the table, expected %d" % totals(day)["01"][1]: state.revenue(str(day), "01"),
        "report": state.reports.get(f"daily-{day}.csv", "none").splitlines(),
        "mails to operations": [mail.subject + " | " + mail.body.strip().replace("\n", " / ")[:200]
                                for mail in state.mails_to(OPERATIONS)],
        "mails to management": len(state.mails_to(MANAGEMENT)),
    }


try:
    machine.start()
    play("a quiet night", date(2026, 11, 3))
    play("store 03 sends nothing", date(2026, 11, 4), stores=("01", "02"))
    play("the export of store 02 is cut off", date(2026, 11, 5), cut=("02",))
    play("the export of store 02 is complete a minute later", date(2026, 11, 6), cut=("02",), repair=True)
finally:
    machine.stop()
print(json.dumps(facts, indent=1, ensure_ascii=False))
