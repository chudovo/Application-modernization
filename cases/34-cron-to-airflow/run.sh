#!/usr/bin/env bash
# Runs the checks against one version.
#   ./run.sh before        the crontab and the old scripts, started the way cron starts them (16 + 2 checks)
#   ./run.sh first-port    the crontab as one DAG, on Airflow                                (16 + 2 checks)
#   ./run.sh after         the finished DAGs and scripts, on Airflow                         (16 + 2 + 2 checks)
#   ./run.sh first-hour    two lines of the crontab copied into a DAG as they stand          (3 checks)
#   ./run.sh real-cron     the harness compared with the cron daemon of this machine; root, six minutes
#   ./run.sh facts VERSION the numbers the README quotes
# before and real-cron need python3 with pytest. The others need Python 3.12 and install Airflow 3.4.1 into
# .venv on the first run (or use the installation named by CASE34_VENV).
set -euo pipefail
cd "$(dirname "$0")"
version="${1:?usage: run.sh before|first-port|after|first-hour|real-cron|facts VERSION}"
python=python3

needs_airflow() { [ "$1" != before ] && [ "$1" != real-cron ]; }

airflow_python() {
    venv="${CASE34_VENV:-.venv}"
    if [ ! -x "$venv/bin/airflow" ]; then
        "${CASE34_PYTHON:-python3.12}" -m venv "$venv"
        "$venv/bin/pip" install -q -r requirements.txt \
            --constraint https://raw.githubusercontent.com/apache/airflow/constraints-3.4.1/constraints-3.12.txt
    fi
    echo "$venv/bin/python"
}

if [ "$version" = facts ]; then
    if needs_airflow "${2:?facts VERSION}"; then python="$(airflow_python)"; fi
    exec "$python" scripts/facts.py "$2"
fi
if needs_airflow "$version"; then python="$(airflow_python)"; fi
CASE34_VERSION="$version" exec "$python" -m pytest contract -q -p no:cacheprovider --tb=short -rA "${@:2}"
