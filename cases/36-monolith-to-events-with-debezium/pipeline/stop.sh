#!/usr/bin/env bash
# Stops what start.sh started.
cd "$(dirname "$0")/.."
for name in consumers connect broker; do
    for f in .run/$name*.pid; do
        [ -f "$f" ] || continue
        kill "$(cat "$f")" 2> /dev/null || true
        rm -f "$f"
    done
done
sleep 1
