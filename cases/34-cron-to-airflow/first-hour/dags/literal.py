"""The first two lines of the crontab copied into a DAG as they stand. Nobody ships this: it fails on the first
run, and loudly. It is here so that the messages of the first hour are on record."""
from datetime import datetime

from airflow.providers.standard.operators.bash import BashOperator
from airflow.sdk import DAG

with DAG(dag_id="literal", schedule="0 1 * * *", start_date=datetime(2026, 1, 1), catchup=False):
    BashOperator(task_id="fetch", bash_command="bin/fetch.sh")
    BashOperator(task_id="load", bash_command="bin/load.py")
