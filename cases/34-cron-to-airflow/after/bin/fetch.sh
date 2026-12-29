#!/bin/sh
# Moves the till exports of one day from incoming/ to work/. The day is an argument: the run knows it.
# May be started again for the same day: an export that was fetched before is not missing.
DAY=${1:?usage: fetch.sh YYYY-MM-DD}
STAMP=$(echo "$DAY" | tr -d -)
cd "$(dirname "$0")/.."

missing=0
while IFS=';' read -r store name; do
    file="sales-$store-$STAMP.csv"
    if [ -f "incoming/$file" ]; then
        mv "incoming/$file" work/
    elif [ ! -f "work/$file" ] && [ ! -f "archive/$file" ]; then
        echo "fehlt: $file ($name)"
        missing=1
    fi
    while [ -f .hold ]; do sleep 0.2; done    # a seam for the tests: a slow transfer
done < etc/stores.csv
exit $missing
