#!/usr/bin/env bash
# Runs the contract against the first port and compares the failing scenarios with the list in the README.
# The build is green only if the first port fails exactly the way the README says.
set -uo pipefail
cd "$(dirname "$0")/Shop.Tests"

dotnet test --nologo --filter "Category=FirstPort" | grep -vE "^\s+at |^--- End|^\s*$" | tee /tmp/first-port.txt
failed=$(grep -oE "^ +Failed [0-9]{2} " /tmp/first-port.txt | awk '{print $2}' | sort -u | tr '\n' ' ')
echo "Failing scenarios: ${failed}"

case "$failed" in
  "04 05 12 14 15 16 17 18 21 ") echo "As documented: 13 of 22 pass." ;;
  *) echo "The first port no longer fails the way the README says."; exit 1 ;;
esac
