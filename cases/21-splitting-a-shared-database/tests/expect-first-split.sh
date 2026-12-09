#!/usr/bin/env bash
# Runs the contract against the first split and compares the failing scenarios with the list in the README.
# Scenario 12 is a race between requests: it fails in almost every run, and a run in which it passes is accepted.
set -uo pipefail
cd "$(dirname "$0")/Split.Tests"

dotnet test --nologo --filter "Category=FirstSplit" | tee /tmp/first-split.txt
failed=$(grep -oE "^ +Failed [0-9]{2} " /tmp/first-split.txt | awk '{print $2}' | sort -u | tr '\n' ' ')
echo "Failing scenarios: ${failed}"

case "$failed" in
  "12 14 15 16 19 20 ") echo "As documented: 14 of 20 pass." ;;
  "14 15 16 19 20 ")    echo "Scenario 12 passed by chance in this run: 15 of 20 pass." ;;
  *) echo "The first split no longer fails the way the README says."; exit 1 ;;
esac
