#!/usr/bin/env bash
# Runs a group of tests against a version that is expected to fail some of them, and checks that exactly the
# tests named in the README pass. The build stays green only while the README stays true.
#   scripts/expect-passed.sh Scenario "01 02 04 05 13"
set -uo pipefail
cd "$(dirname "$0")/.."
kind=$1; expected=$(echo $2)
dotnet test tests/Attachments.Tests --no-build --nologo --filter "Kind=$kind" --logger "console;verbosity=detailed" > /tmp/attachments-test.log 2>&1
grep -E "^\s+(Passed|Failed) |RECORD|Total tests|Passed:|Failed:|APP FATAL" /tmp/attachments-test.log
passed=$(echo $(grep -E "^\s+Passed " /tmp/attachments-test.log | awk '{print $2}' | sort))
echo "passed: [$passed]   expected: [$expected]"
[ "$passed" = "$expected" ]
