#!/usr/bin/env bash
# The interest run, and then two seconds in which a second copy of the job can be started.
$REAL_INTRUN
code=$?
sleep 2
exit $code
