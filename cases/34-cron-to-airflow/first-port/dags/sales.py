"""The crontab of the user etl as a DAG, the way a tutorial writes it: the five lines become five tasks,
the order of the lines becomes the arrows, and failures are retried. The scripts are the old ones."""
import os
from datetime import datetime, timedelta

from airflow.providers.standard.operators.bash import BashOperator
from airflow.sdk import DAG

HOME = os.environ.get("ETL_HOME", "/srv/etl")
RETRY_DELAY = int(os.environ.get("ETL_TEST_RETRY_DELAY", "300"))    # seconds; the tests do not wait five minutes

default_args = {
    "retries": 2,
    "retry_delay": timedelta(seconds=RETRY_DELAY),
}

with DAG(
    dag_id="sales",
    schedule="0 1 * * *",
    start_date=datetime(2026, 1, 1),
    catchup=False,
    default_args=default_args,
):
    # the space after .sh is needed: a command that ends in .sh is taken for the name of a template file
    fetch = BashOperator(task_id="fetch", bash_command=f"cd {HOME} && bin/fetch.sh ")
    load = BashOperator(task_id="load", bash_command=f"cd {HOME} && bin/load.py")
    corrections = BashOperator(task_id="corrections", bash_command=f"cd {HOME} && bin/corrections.py")
    summarize = BashOperator(task_id="summarize", bash_command=f"cd {HOME} && bin/summarize.py")
    report = BashOperator(task_id="report", bash_command=f"cd {HOME} && bin/report.py")

    fetch >> load >> corrections >> summarize >> report
