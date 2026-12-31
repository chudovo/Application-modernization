#!/usr/bin/env bash
# Starts one Kafka broker (KRaft) and one Kafka Connect worker with the Debezium plugin, both as local
# processes. State and logs are in .run/. Ports: 9092 (broker), 8083 (Connect REST).
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
[ -d .tools/kafka ] || pipeline/install.sh
pipeline/stop.sh
rm -rf .run && mkdir -p .run/logs
K=.tools/kafka

cat > .run/broker.properties <<P
process.roles=broker,controller
node.id=1
controller.quorum.bootstrap.servers=localhost:9093
listeners=PLAINTEXT://localhost:9092,CONTROLLER://localhost:9093
advertised.listeners=PLAINTEXT://localhost:9092
controller.listener.names=CONTROLLER
listener.security.protocol.map=CONTROLLER:PLAINTEXT,PLAINTEXT:PLAINTEXT
log.dirs=$ROOT/.run/kafka-data
num.partitions=3
offsets.topic.replication.factor=1
transaction.state.log.replication.factor=1
transaction.state.log.min.isr=1
share.coordinator.state.topic.replication.factor=1
group.initial.rebalance.delay.ms=0
P

cat > .run/connect.properties <<P
bootstrap.servers=localhost:9092
group.id=connect
listeners=http://localhost:8083
plugin.path=$ROOT/.tools/plugins
key.converter=org.apache.kafka.connect.json.JsonConverter
value.converter=org.apache.kafka.connect.json.JsonConverter
key.converter.schemas.enable=false
value.converter.schemas.enable=false
offset.storage.topic=connect-offsets
offset.storage.replication.factor=1
offset.storage.partitions=1
config.storage.topic=connect-configs
config.storage.replication.factor=1
status.storage.topic=connect-status
status.storage.replication.factor=1
status.storage.partitions=1
# Kafka Connect stores how far a connector has read every 60 s by default. The checks do not want to wait that long.
offset.flush.interval.ms=10000
P

export KAFKA_HEAP_OPTS="-Xms256m -Xmx512m" LOG_DIR="$ROOT/.run/logs"
"$K/bin/kafka-storage.sh" format --standalone -t "$("$K/bin/kafka-storage.sh" random-uuid)" -c .run/broker.properties > .run/logs/format.log
nohup "$K/bin/kafka-server-start.sh" .run/broker.properties > .run/logs/broker.out 2>&1 &
echo $! > .run/broker.pid
for i in $(seq 60); do
    "$K/bin/kafka-topics.sh" --bootstrap-server localhost:9092 --list > /dev/null 2>&1 && break
    sleep 1
done
pipeline/connect.sh
echo "broker and Connect are up"
