#!/usr/bin/env bash
# Builds the environment the way the server was built: the wiki page, then four years of fixes.
set -euo pipefail
cd "$(dirname "$0")/.."
before/runbook.sh
[ "${1:-}" = "--runbook-only" ] || before/hotfixes.sh
