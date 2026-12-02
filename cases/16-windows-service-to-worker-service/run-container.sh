#!/usr/bin/env bash
# Starts the worker the way a careful platform would: read-only file system, no privileges, data in a mounted folder.
#   ./run-container.sh dispatch:after /tmp/dispatch
# The scenarios then run against that folder:
#   DISPATCH_DATA=/tmp/dispatch dotnet test tests/Dispatch.Tests --filter "Kind=Scenario|Kind=Kill"
set -euo pipefail
image=${1:-dispatch:after}
data=${2:-/tmp/dispatch}

# The folders are shared between whoever delivers the files and the user the container runs as.
mkdir -p "$data"/{inbox,work,outbox,archive,rejected}
chmod -R 777 "$data"

docker rm -f dispatch >/dev/null 2>&1 || true
docker run -d --name dispatch \
  --read-only --tmpfs /tmp --cap-drop ALL --security-opt no-new-privileges \
  -e Dispatch__DataRoot=/data \
  -e Dispatch__PollMilliseconds=500 \
  -e Dispatch__QuietPeriodMilliseconds=3000 \
  -e Dispatch__SimulatedWorkPerLineMilliseconds=50 \
  -v "$data":/data "$image"
