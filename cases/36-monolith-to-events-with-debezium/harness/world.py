"""Everything a check needs: a fresh database, the shop of one version, and for the two pipeline versions
a connector and three consumers. The broker and Kafka Connect are started by pipeline/start.sh."""
import importlib.util
import json
import os
import signal
import subprocess
import sys
import time
import urllib.error
import urllib.request
from datetime import date
from pathlib import Path

import psycopg
from confluent_kafka import Consumer, TopicPartition
from confluent_kafka.admin import AdminClient, NewTopic

ROOT = Path(__file__).resolve().parent.parent
ADMIN = "postgresql://debezium:debezium@localhost:5432/shop"
CONNECT = "http://localhost:8083"
BROKER = {"bootstrap.servers": "127.0.0.1:9092"}
SERVICES = ("shipping", "loyalty", "mail")
LONG = 20  # seconds a check waits for something that has to happen


def load_shop(version):
    spec = importlib.util.spec_from_file_location(f"shop_{version.replace('-', '_')}", ROOT / version / "shop.py")
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module.Shop()


def rest(method, path, body=None):
    request = urllib.request.Request(
        CONNECT + path, method=method, data=None if body is None else json.dumps(body).encode(),
        headers={"Content-Type": "application/json"},
    )
    try:
        with urllib.request.urlopen(request, timeout=30) as response:
            text = response.read()
            return json.loads(text) if text else None
    except urllib.error.HTTPError as e:
        if e.code == 404:
            return None
        raise


class World:
    def __init__(self, version):
        self.version = version
        self.pipeline = version != "before"
        self.db = None
        self.shop = None
        self.prefix = None
        self.consumers = {}
        self.run = 0

    # ---------------------------------------------------------------------------------------- start and stop

    def start(self, history=None, connector=True):
        """A fresh database. history(shop) runs under the application of before/, as the years before the
        migration did."""
        self.stop()
        self.db = psycopg.connect(ADMIN, autocommit=True)
        for (slot,) in self.sql("select slot_name from pg_replication_slots"):
            self.drop_slot(slot)
        self.sql("drop publication if exists dbz_publication")
        self.sql("drop publication if exists shop_outbox")
        self.script("db/schema.sql")
        if history:
            old = load_shop("before")
            history(old)
            old.conn.close()
        if self.pipeline:
            self.script("db/split.sql")
            if self.version == "after":
                self.script("db/after.sql")
        self.shop = load_shop(self.version)
        if self.pipeline:
            self.run += 1
            self.prefix = f"shop{os.getpid()}x{self.run}"
            admin = AdminClient(BROKER)
            for future in admin.create_topics([NewTopic(t, 3, 1) for t in self.topics()]).values():
                future.result()
            if connector:
                self.start_connector()
            self.start_consumers()
        return self

    def stop(self):
        self.stop_consumers()
        if self.pipeline:
            for name in rest("GET", "/connectors") or []:
                rest("DELETE", f"/connectors/{name}")
        if self.shop:
            self.shop.conn.close()
            self.shop = None
        if self.db:
            self.db.close()
            self.db = None

    def script(self, path):
        subprocess.run(
            ["psql", ADMIN, "-q", "-v", "ON_ERROR_STOP=1", "-f", str(ROOT / path)],
            check=True, stdout=subprocess.DEVNULL, env={**os.environ, "PGOPTIONS": "--client-min-messages=warning"},
        )

    def sql(self, query, params=None):
        cur = self.db.execute(query, params)
        return cur.fetchall() if cur.description else []

    def drop_slot(self, slot):
        deadline = time.time() + LONG
        while True:
            self.sql("select pg_terminate_backend(active_pid) from pg_replication_slots where slot_name = %s and active", (slot,))
            try:
                self.sql("select pg_drop_replication_slot(%s)", (slot,))
                return
            except psycopg.errors.ObjectInUse:
                if time.time() > deadline:
                    raise
                time.sleep(0.2)

    # ------------------------------------------------------------------------------------------- the pipeline

    def topics(self):
        if self.version == "first-port":
            return [f"{self.prefix}.shop.orders", f"{self.prefix}.shop.order_lines"]
        return [f"{self.prefix}.events.order"]

    def connector_config(self):
        config = json.loads((ROOT / self.version / "connector.json").read_text())
        # the only changes to the file: every start of the checks gets topics of its own
        config["topic.prefix"] = self.prefix
        if "transforms.outbox.route.topic.replacement" in config:
            config["transforms.outbox.route.topic.replacement"] = self.prefix + ".events.${routedByValue}"
        return config

    def start_connector(self):
        rest("PUT", "/connectors/shop/config", self.connector_config())
        self.wait_connector()

    def wait_connector(self):
        def running():
            status = rest("GET", "/connectors/shop/status")
            tasks = (status or {}).get("tasks") or []
            return tasks and all(t["state"] == "RUNNING" for t in tasks)
        self.eventually(running, 90, "the connector does not run")

    def start_consumers(self, only=None):
        (ROOT / ".run/logs").mkdir(parents=True, exist_ok=True)
        for service in only or SERVICES:
            log = open(ROOT / f".run/logs/consumer-{service}.log", "a")
            # what systemd or Kubernetes would do: start it again when it ends
            loop = f'while true; do "{sys.executable}" "{ROOT}/{self.version}/consumers.py" {service}; sleep 1; done'
            self.consumers[service] = subprocess.Popen(
                ["bash", "-c", loop], stdout=log, stderr=log, start_new_session=True,
                env={**os.environ, "PIPELINE_PREFIX": self.prefix},
            )

    def stop_consumers(self, only=None):
        for service in only or list(self.consumers):
            process = self.consumers.pop(service)
            try:
                os.killpg(process.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            process.wait()

    def kill_connect(self):
        """kill -9 for the Kafka Connect worker: no offsets are written on the way out."""
        pid = int((ROOT / ".run/connect.pid").read_text())
        os.kill(pid, signal.SIGKILL)
        while True:
            try:
                os.kill(pid, 0)
                time.sleep(0.1)
            except ProcessLookupError:
                return

    def start_connect(self):
        subprocess.run([str(ROOT / "pipeline/connect.sh")], check=True)
        self.wait_connector()

    def lag(self):
        total = 0
        for service in SERVICES:
            topics = self.topics() if (service == "shipping" or self.version == "after") else self.topics()[:1]
            consumer = Consumer({**BROKER, "group.id": f"{self.prefix}-{service}"})
            try:
                partitions = [TopicPartition(t, p) for t in topics for p in range(3)]
                for tp in consumer.committed(partitions, timeout=10):
                    high = consumer.get_watermark_offsets(tp, timeout=10)[1]
                    total += high - max(tp.offset, 0)
            finally:
                consumer.close()
        return total

    def messages(self):
        """Every message of every topic of this pipeline: (topic, key, value, headers)."""
        consumer = Consumer({**BROKER, "group.id": f"{self.prefix}-reader-{time.time()}", "enable.auto.commit": False})
        names = [t for t in consumer.list_topics(timeout=10).topics if self.prefix in t]
        partitions = [TopicPartition(t, p, 0) for t in names for p in consumer.list_topics(t, timeout=10).topics[t].partitions]
        ends = {(tp.topic, tp.partition): consumer.get_watermark_offsets(tp, timeout=10)[1] for tp in partitions}
        todo = {k for k, end in ends.items() if end > 0}
        consumer.assign([tp for tp in partitions if (tp.topic, tp.partition) in todo])
        out = []
        while todo:
            msg = consumer.poll(5)
            if msg is None or msg.error():
                continue
            out.append((msg.topic(), msg.key(), msg.value(), dict(msg.headers() or [])))
            if msg.offset() + 1 >= ends[(msg.topic(), msg.partition())]:
                todo.discard((msg.topic(), msg.partition()))
        consumer.close()
        return out

    # ------------------------------------------------------------------------------------- waiting and reading

    def eventually(self, condition, timeout=LONG, message="it did not happen"):
        deadline = time.time() + timeout
        while True:
            result = condition()
            if result:
                return result
            if time.time() > deadline:
                raise AssertionError(f"{message} within {timeout} s")
            time.sleep(0.05)

    def settle(self, timeout=60):
        """Returns when everything written so far has been handled by all three parts."""
        if not self.pipeline:
            return
        marker = self.shop.place_order(0, "marker@example.com", "-", "Marker 1, 00000 Nowhere", [("M", 1, "1.00")], date(2030, 1, 1))
        self.eventually(
            lambda: self.shipment(marker) and self.shipment(marker)["lines"] and self.mails(marker)
            and self.sql("select 1 from loyalty.bookings where order_id = %s", (marker,)),
            timeout, "the pipeline did not get through",
        )
        self.eventually(lambda: self.lag() == 0, timeout, "the consumers did not catch up")

    def shipment(self, order_id):
        rows = self.sql("select status, address, instructions, deliver_on from shipping.shipments where order_id = %s", (order_id,))
        if not rows:
            return None
        lines = self.sql("select line_no, article, qty from shipping.shipment_lines where order_id = %s order by line_no", (order_id,))
        return dict(status=rows[0][0], address=rows[0][1], instructions=rows[0][2], deliver_on=rows[0][3], lines=lines)

    def mails(self, order_id):
        return [r[0] for r in self.sql("select kind from mail.queue where order_id = %s order by id", (order_id,))]

    def turnover(self, customer_id):
        rows = self.sql("select turnover_cents from loyalty.accounts where customer_id = %s", (customer_id,))
        return rows[0][0] if rows else None
