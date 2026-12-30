#!/usr/bin/env bash
# The nightly job of the first port. It takes no day: the models decide what is new.
set -euo pipefail
cd "$(dirname "$0")"
exec "${DBT:-dbt}" build --profiles-dir . "${@:2}"
