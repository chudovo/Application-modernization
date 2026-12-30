#!/usr/bin/env bash
# The nightly job. Without an argument it works on yesterday; with a day it runs that night again.
set -euo pipefail
cd "$(dirname "$0")"
day="${1:-}"
exec "${DBT:-dbt}" build --profiles-dir . ${day:+--vars "{day: '$day'}"} "${@:2}"
