#!/bin/sh
# Moves the till exports of one day from incoming/ to work/. Without an argument: yesterday.
DAY=${1:-$(date -d "$(bin/clock +%F) -1 day" +%F)}
STAMP=$(echo "$DAY" | tr -d -)

missing=0
while IFS=';' read -r store name; do
    file="sales-$store-$STAMP.csv"
    if [ -f "incoming/$file" ]; then
        mv "incoming/$file" work/
    else
        echo "fehlt: $file ($name)"
        missing=1
    fi
    while [ -f .hold ]; do sleep 0.2; done    # a seam for the tests: a slow transfer
done < etc/stores.csv
exit $missing
