#!/usr/bin/env bash
# The interest run writes half of its files and ends with exit code 1: an exception nobody caught in a JVM.
$REAL_INTRUN
for f in "$DD_ACCTOUT" "$DD_GLOUT"; do [ -f "$f" ] && truncate -s $(( $(stat -c %s "$f") / 2 )) "$f"; done
echo 'Exception in thread "main" java.lang.IllegalStateException' >&2
exit 1
