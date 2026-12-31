#!/usr/bin/env bash
# Starts the Kafka Connect worker and waits until its REST interface answers.
set -euo pipefail
cd "$(dirname "$0")/.."
export KAFKA_HEAP_OPTS="-Xms256m -Xmx768m" LOG_DIR="$PWD/.run/logs"
nohup .tools/kafka/bin/connect-distributed.sh .run/connect.properties >> .run/logs/connect.out 2>&1 &
echo $! > .run/connect.pid
for i in $(seq 90); do
    curl -fs localhost:8083/connectors > /dev/null 2>&1 && exit 0
    sleep 1
done
echo "Connect did not start; see .run/logs/connect.out" >&2
exit 1
