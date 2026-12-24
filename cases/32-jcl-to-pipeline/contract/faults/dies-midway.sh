#!/usr/bin/env bash
# The interest run writes half of its files and is killed: an abend on the host, a killed container elsewhere.
$REAL_INTRUN
for f in "$DD_ACCTOUT" "$DD_GLOUT"; do [ -f "$f" ] && truncate -s $(( $(stat -c %s "$f") / 2 )) "$f"; done
kill -9 $$
