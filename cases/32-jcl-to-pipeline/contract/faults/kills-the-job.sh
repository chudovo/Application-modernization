#!/usr/bin/env bash
# The machine goes away in the middle of the interest run: the job itself is killed, not only the program.
$REAL_INTRUN
for f in "$DD_ACCTOUT" "$DD_GLOUT"; do [ -f "$f" ] && truncate -s $(( $(stat -c %s "$f") / 2 )) "$f"; done
kill -9 $PPID
kill -9 $$
