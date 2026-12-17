#!/usr/bin/env bash
# Enters three orders, so that there is something to lose.
. "$(dirname "$0")/env.sh"
for customer in "Altbestand AG" "Becker GmbH" "Mueller Maschinenbau"; do
  curl -sf -X POST "http://127.0.0.1:$SHOP_PORT/orders" -H 'Content-Type: application/json' \
    -d "{\"customer\": \"$customer\", \"total_cents\": 12900}" >/dev/null
done
curl -sf "http://127.0.0.1:$SHOP_PORT/orders"; echo
