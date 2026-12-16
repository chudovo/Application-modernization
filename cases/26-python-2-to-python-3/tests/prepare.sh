#!/bin/sh
# Creates the data directories and lets the old application on Python 2.7 write the seed.
set -e
cd "$(dirname "$0")/.."
mkdir -p .data/seed .data/before .data/first-port .data/after
RUN_AS="${RUN_AS:-$(id -u):$(id -g)}" docker compose --profile tools run --rm seed
ls -R .data/seed
