"""The loop every consumer runs: read a message, handle it in one database transaction, commit the offset.

A consumer that raises ends its process. Whatever supervises it starts it again, and it reads the same
message again.
"""
import os
import sys

import psycopg
from confluent_kafka import Consumer, KafkaException

PREFIX = os.environ.get("PIPELINE_PREFIX", "shop")


def run(service, topics, handle):
    consumer = Consumer({
        "bootstrap.servers": "127.0.0.1:9092",
        "group.id": f"{PREFIX}-{service}",
        "auto.offset.reset": "earliest",
        "enable.auto.commit": False,
    })
    consumer.subscribe(topics)
    conn = psycopg.connect(f"postgresql://{service}:{service}@localhost:5432/shop")
    print(f"{service}: reading {', '.join(topics)}", flush=True)
    while True:
        msg = consumer.poll(1.0)
        if msg is None:
            continue
        if msg.error():
            raise KafkaException(msg.error())
        try:
            with conn.transaction(), conn.cursor() as cur:
                handle(cur, msg)
        except Exception as e:
            print(f"{service}: {msg.topic()}[{msg.partition()}]@{msg.offset()}: {e!r}", file=sys.stderr, flush=True)
            raise
        consumer.commit(message=msg, asynchronous=False)
