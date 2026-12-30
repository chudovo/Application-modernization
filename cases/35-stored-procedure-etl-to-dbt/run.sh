#!/usr/bin/env bash
# Runs the checks against one version of the nightly job.
#   ./run.sh before        the stored procedures                                (16 + 3 checks)
#   ./run.sh first-port    each procedure as a dbt model, the way a tutorial does it  (16 + 5 checks)
#   ./run.sh after         the finished dbt project                             (16 + 3 + 5 checks)
#   ./run.sh month VERSION a generated month under the procedures and under VERSION, table against table
# Needs a local PostgreSQL 16 prepared by db/setup.sh and Python 3.12; dbt 1.12 is installed into .venv on the
# first run.
set -euo pipefail
cd "$(dirname "$0")"
version="${1:?usage: run.sh before|first-port|after|month VERSION}"
if [ ! -x .venv/bin/dbt ]; then
    "${CASE35_PYTHON:-python3.12}" -m venv .venv
    .venv/bin/pip install -q -r requirements.txt
fi
if [ "$version" = month ]; then
    exec .venv/bin/python scripts/month.py "${2:?month VERSION}"
fi
CASE35_VERSION="$version" exec .venv/bin/python -m pytest contract -q -p no:cacheprovider --tb=short -rA "${@:2}"
