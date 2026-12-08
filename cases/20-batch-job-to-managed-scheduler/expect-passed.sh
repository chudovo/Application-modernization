#!/usr/bin/env bash
# Runs a group of tests against a version that is expected to fail some of them, and checks that exactly the
# tests named in the README pass. The build stays green only while the README stays true.
#   ./expect-passed.sh Scenario "08"            the scenarios whose number is listed pass, all others fail
#   ./expect-passed.sh Platform "" "P1"         either of two outcomes, for a test whose failure depends on timing
set -uo pipefail
cd "$(dirname "$0")"
kind=$1; expected=$(echo $2); alternative=$(echo ${3-$2})
dotnet test tests/Billing.Tests --no-build --nologo --filter "Kind=$kind" --logger "console;verbosity=detailed" > /tmp/billing-test.log 2>&1
grep -E "^\s+(Passed|Failed) |RECORD|Total tests|Passed:|Failed:" /tmp/billing-test.log
passed=$(echo $(grep -E "^\s+Passed " /tmp/billing-test.log | awk '{print $2}' | sort))
echo "passed: [$passed]   expected: [$expected]$([ "$alternative" != "$expected" ] && echo " or [$alternative]")"
[ "$passed" = "$expected" ] || [ "$passed" = "$alternative" ]
