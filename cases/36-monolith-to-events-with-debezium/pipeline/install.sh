#!/usr/bin/env bash
# Downloads Apache Kafka and the Debezium connector for PostgreSQL into .tools/ (about 190 MB, once).
set -euo pipefail
cd "$(dirname "$0")/.."
KAFKA=4.4.0
DEBEZIUM=3.8.0.Final
mkdir -p .tools/plugins
if [ ! -d .tools/kafka ]; then
    curl -fsSL --retry 8 --retry-all-errors --retry-delay 5 "https://downloads.apache.org/kafka/$KAFKA/kafka_2.13-$KAFKA.tgz" -o .tools/kafka.tgz \
        || curl -fsSL --retry 8 --retry-all-errors --retry-delay 5 "https://archive.apache.org/dist/kafka/$KAFKA/kafka_2.13-$KAFKA.tgz" -o .tools/kafka.tgz
    tar -xzf .tools/kafka.tgz -C .tools && mv ".tools/kafka_2.13-$KAFKA" .tools/kafka && rm .tools/kafka.tgz
fi
if [ ! -d .tools/plugins/debezium-connector-postgres ]; then
    curl -fsSL --retry 8 --retry-all-errors --retry-delay 5 "https://repo1.maven.org/maven2/io/debezium/debezium-connector-postgres/$DEBEZIUM/debezium-connector-postgres-$DEBEZIUM-plugin.tar.gz" \
        -o .tools/debezium.tgz
    tar -xzf .tools/debezium.tgz -C .tools/plugins && rm .tools/debezium.tgz
fi
echo "Kafka $KAFKA, Debezium $DEBEZIUM"
