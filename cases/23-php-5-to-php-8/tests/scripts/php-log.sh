#!/usr/bin/env bash
# What PHP wrote to the error log of a container since it started, grouped by kind.
#   scripts/php-log.sh first-port          prints the counts
#   scripts/php-log.sh --none after        fails if there is a single line
set -euo pipefail
cd "$(dirname "$0")/../.."
must_be_empty=0
if [ "${1:-}" = "--none" ]; then must_be_empty=1; shift; fi
for service in "$@"; do
  lines=$(docker compose logs --no-color "$service" 2>&1 | grep -o 'PHP [A-Za-z ]*:  .*' || true)
  count=$(printf '%s' "$lines" | grep -c . || true)
  echo "RESULT PHP log of $service: $count lines"
  printf '%s\n' "$lines" | sed -E 's/ in \/var\/www.*//; s/"[^"]*"/"..."/g; s/Duplicate entry .*/Duplicate entry .../' | sort | uniq -c | sort -rn | sed 's/^/  /' | grep -v '^ *1 *$' || true
  if [ "$must_be_empty" = 1 ] && [ "$count" != 0 ]; then exit 1; fi
done
