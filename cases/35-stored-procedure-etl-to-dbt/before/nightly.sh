#!/usr/bin/env bash
# What the job of the database server starts every night at two. With a day as argument it loads that night again.
set -euo pipefail
day="${1:-}"
exec psql "${WAREHOUSE:-postgresql://etl:etl@localhost:5432/warehouse}" -q -v ON_ERROR_STOP=1 \
    -c "CALL etl.nightly(${day:+'$day'})"
