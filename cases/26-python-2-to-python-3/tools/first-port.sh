#!/bin/sh
# Rebuilds the first port from before/: the output of 2to3, then the eight lines changed by hand
# (first-port.patch) until the walk in tests/test_smoke.py answered 200 on every page.
# Writes to the directory given (default: first-port). The build writes to another directory and
# compares, to show that first-port/ contains nothing else.
set -e
cd "$(dirname "$0")/.."
out="${1:-first-port}"
tools/2to3.sh "$out"
patch -s -p1 --no-backup-if-mismatch -d "$out" < first-port.patch
grep -c '^+[^+]' first-port.patch | sed 's/^/lines changed by hand after 2to3: /'
