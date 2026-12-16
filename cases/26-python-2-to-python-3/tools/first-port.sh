#!/bin/sh
# Rebuilds first-port/ from before/: the output of 2to3, then the eight lines changed by hand
# (first-port.patch) until the walk in tests/test_smoke.py answered 200 on every page.
set -e
cd "$(dirname "$0")/.."
tools/2to3.sh first-port
patch -s -p1 --no-backup-if-mismatch -d first-port < first-port.patch
grep -c '^+[^+]' first-port.patch | sed 's/^/lines changed by hand after 2to3: /'
