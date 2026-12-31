#!/usr/bin/env bash
# Runs the checks against one version.
#   ./run.sh before        the application that does everything in one transaction
#   ./run.sh first-port    Debezium on the two tables, three consumers of row changes
#   ./run.sh after         an outbox, Debezium on the outbox, three consumers of events
#   ./run.sh day VERSION   a generated day under the old application and under VERSION, table against table
# Needs a local PostgreSQL 16 prepared by db/setup.sh, Java 17 or later and Python 3.12. Kafka and Debezium are
# downloaded into .tools/ on the first run, the Python packages into .venv.
set -euo pipefail
cd "$(dirname "$0")"
version="${1:?usage: run.sh before|first-port|after|day VERSION}"
if [ ! -x .venv/bin/pytest ]; then
    "${CASE36_PYTHON:-python3.12}" -m venv .venv
    .venv/bin/pip install -q -r requirements.txt
fi
if [ "$version" != before ] && ! curl -fs localhost:8083/connectors > /dev/null 2>&1; then
    pipeline/start.sh
fi
if [ "$version" = day ]; then
    exec .venv/bin/python scripts/day.py "${2:?day VERSION}"
fi
CASE36_VERSION="$version" exec .venv/bin/pytest contract -q -p no:cacheprovider --tb=short -rA "${@:2}"
