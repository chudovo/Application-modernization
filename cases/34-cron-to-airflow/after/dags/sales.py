"""The nightly sales jobs of the old crontab as two DAGs.

Two of the four gaps in the crontab were dependencies: load after fetch, and corrections, totals and report in a
row. They are arrows now. The gap between half past one and half past five was something else: the stores may
send corrections until five. That one stays a schedule.

Everything cron did without being asked is written down here: the time zone of the server, the day a run works
on, what happens after a script has failed, and who gets a mail."""
import os
import subprocess
from datetime import timedelta

import pendulum
from airflow.exceptions import AirflowException
from airflow.sdk import DAG, CronTriggerTimetable, task

HOME = os.environ.get("ETL_HOME", "/srv/etl")
RETRY_DELAY = int(os.environ.get("ETL_TEST_RETRY_DELAY", "300"))    # seconds; the tests do not wait five minutes
BERLIN = "Europe/Berlin"
OPERATIONS = "betrieb@example.com"
MANAGEMENT = "filialleitung@example.com"


def business_day(dag_run):
    """The day a run works on: the calendar day in Germany before the night the run belongs to.
    It comes from the run, so a run that is repeated a week later works on the same day."""
    moment = dag_run.logical_date or dag_run.run_after
    return pendulum.instance(moment).in_timezone(BERLIN).subtract(days=1).to_date_string()


def mail_operations(context):
    """cron mailed whatever a job printed. A task that has used up its attempts mails what the script printed."""
    instance = context["ti"]
    subprocess.run(
        [f"{HOME}/bin/notify.py", OPERATIONS, f"Airflow: {instance.dag_id}.{instance.task_id} fehlgeschlagen"],
        input=str(context.get("exception")), text=True, check=True)


def script(name, *arguments, **options):
    """A task that starts bin/<name> for the day of the run. A failure carries the output of the script."""

    @task(task_id=name.split(".")[0], **options)
    def run(dag_run=None):
        result = subprocess.run([f"{HOME}/bin/{name}", business_day(dag_run), *arguments],
                                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
        print(result.stdout)
        if result.returncode != 0:
            raise AirflowException(result.stdout.strip() or f"{name}: exit code {result.returncode}")

    return run()


default_args = {
    "retries": 2,
    "retry_delay": timedelta(seconds=RETRY_DELAY),
    "on_failure_callback": mail_operations,
}

with DAG(
    dag_id="sales_night",
    schedule=CronTriggerTimetable("0 1 * * *", timezone=BERLIN),
    start_date=pendulum.datetime(2026, 1, 1, tz=BERLIN),
    catchup=False,
    max_active_runs=1,
    default_args=default_args,
):
    # a missing export fails fetch, after two more attempts; the exports that did arrive are loaded all the same
    script("fetch.sh") >> script("load.py", trigger_rule="all_done")

with DAG(
    dag_id="sales_morning",
    schedule=CronTriggerTimetable("30 5 * * *", timezone=BERLIN),
    start_date=pendulum.datetime(2026, 1, 1, tz=BERLIN),
    catchup=False,
    max_active_runs=1,
    default_args=default_args,
):
    # the report goes out every morning, with whatever the night has brought in
    (script("corrections.py")
     >> script("summarize.py", trigger_rule="all_done")
     >> script("report.py", MANAGEMENT, trigger_rule="all_done"))
