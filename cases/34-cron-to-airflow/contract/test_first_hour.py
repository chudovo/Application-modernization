"""What happens when lines of the crontab are copied into a DAG as they stand (first-hour/dags/literal.py), and
what the scheduler does with a DAG nobody has started. All of it is loud and found on the first day; it is kept
here so that the messages are on record. Nothing in these checks asks for a run: the scheduler starts it."""
from datetime import datetime, timedelta, timezone

import pytest

UTC = timezone.utc


@pytest.fixture(scope="module")
def first_run(host):
    runs = host.first_runs["literal"]
    tasks = {task["task_id"]: task for task in host.task_instances("literal", runs[0]["dag_run_id"])}
    logs = {name: host.task_log("literal", runs[0]["dag_run_id"], name) for name in tasks}
    return runs, tasks, logs


def test_h01_a_command_that_ends_in_sh_is_taken_for_a_template_file(first_run):
    _, tasks, logs = first_run
    assert tasks["fetch"]["state"] == "failed"
    assert "TemplateNotFound" in logs["fetch"] and "bin/fetch.sh" in logs["fetch"]


def test_h02_a_command_is_not_started_in_the_home_directory(first_run):
    _, tasks, logs = first_run
    assert tasks["load"]["state"] == "failed"
    assert "bin/load.py: No such file or directory" in logs["load"]
    assert "exit code 127" in logs["load"]


def test_h03_the_scheduler_starts_the_last_night_as_soon_as_the_dag_is_there(host, first_run):
    runs, _, _ = first_run
    assert len(runs) == 1 and runs[0]["run_type"] == "scheduled"
    last_one_o_clock = host.started.replace(hour=1, minute=0, second=0, microsecond=0)
    if last_one_o_clock > host.started:
        last_one_o_clock -= timedelta(days=1)
    assert datetime.fromisoformat(runs[0]["logical_date"].replace("Z", "+00:00")) == last_one_o_clock
    began = datetime.fromisoformat(runs[0]["start_date"].replace("Z", "+00:00"))
    assert timedelta(0) <= began - host.started < timedelta(minutes=3)
    print(f"Airflow started {host.started:%H:%M:%S} UTC, run for {runs[0]['logical_date']} began {began:%H:%M:%S} UTC")
