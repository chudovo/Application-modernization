"""The database server of the case and the three ways to run a night on it."""
import os
import signal
import subprocess
import time
from collections import namedtuple

import psycopg2

HERE = os.path.dirname(os.path.abspath(__file__))
CASE = os.path.dirname(HERE)
HOST, PORT = os.environ.get("PGHOST", "localhost"), os.environ.get("PGPORT", "5432")
URL = f"postgresql://etl:etl@{HOST}:{PORT}/warehouse"
HISTORY = "2026-10-30"
READER = f"postgresql://reporting:reporting@{HOST}:{PORT}/warehouse"

Night = namedtuple("Night", "ok output seconds")


def dbt():
    for candidate in (os.environ.get("DBT"), os.path.join(CASE, ".venv", "bin", "dbt")):
        if candidate and os.path.exists(candidate):
            return candidate
    return "dbt"


class Warehouse:
    """One version of the nightly job on the warehouse of db/schema.sql."""

    def __init__(self, version):
        self.version = version
        self.env = dict(os.environ, WAREHOUSE=URL, DBT=dbt(), PGHOST=HOST, PGPORT=PORT,
                        DBT_SEND_ANONYMOUS_USAGE_STATS="false", NO_COLOR="1")

    # the server ------------------------------------------------------------------------------------------------
    def connect(self, url=URL):
        con = psycopg2.connect(url)
        con.autocommit = True
        return con

    def sql(self, statement, *args, url=URL):
        con = self.connect(url)
        try:
            with con.cursor() as cur:
                cur.execute(statement, args or None)
                return cur.fetchall() if cur.description else None
        finally:
            con.close()

    def reset(self):
        """The warehouse as it stands on the server: tables, grants, the view of controlling, the procedures, and
        one day of October that the procedure loaded long ago. The checks look at November."""
        for name in ("db/schema.sql", "before/procedures.sql"):
            subprocess.run(["psql", URL, "-q", "-v", "ON_ERROR_STOP=1", "-f", os.path.join(CASE, name)],
                           check=True, capture_output=True)
        self.master_data([("A100", "LEBENSMITTEL", "7.0")], [("01", "Nord", "2019-01-01")])
        self.deliver([dict(line_id="20261030-01-0001", sold_on=HISTORY, store="01", article="A100", qty="1", gross="4,99")])
        self.sql("CALL etl.nightly(%s)", HISTORY)
        self.sql("TRUNCATE src.sales_lines")

    # the source ------------------------------------------------------------------------------------------------
    def deliver(self, lines):
        """The import of the till export: the table is emptied and filled, as every night."""
        con = self.connect()
        with con.cursor() as cur:
            cur.execute("TRUNCATE src.sales_lines")
            cur.executemany("INSERT INTO src.sales_lines VALUES (%s, %s, %s, %s, %s, %s)",
                            [(l["line_id"], l["sold_on"], l["store"], l["article"], l["qty"], l["gross"]) for l in lines])
        con.close()

    def master_data(self, articles, regions):
        con = self.connect()
        with con.cursor() as cur:
            cur.execute("TRUNCATE src.articles, src.store_region")
            cur.executemany("INSERT INTO src.articles VALUES (%s, %s, %s)", articles)
            cur.executemany("INSERT INTO src.store_region VALUES (%s, %s, %s)", regions)
        con.close()

    # the night -------------------------------------------------------------------------------------------------
    def command(self, day, version=None, extra=()):
        version = version or self.version
        script = "nightly.sh" if version == "before" else "night.sh"
        return [os.path.join(CASE, version, script), str(day), *extra]

    def night(self, day, version=None, extra=()):
        began = time.time()
        done = subprocess.run(self.command(day, version, extra), env=self.env, capture_output=True, text=True)
        return Night(done.returncode == 0, done.stdout + done.stderr, time.time() - began)

    def night_cut_off(self, day, table):
        """Starts a night and ends the database session of the job at the moment it wants to write to `table`."""
        guard = self.connect()
        guard.autocommit = False
        with guard.cursor() as cur:
            cur.execute(f"LOCK TABLE {table} IN ACCESS EXCLUSIVE MODE")
        job = subprocess.Popen(self.command(day), env=self.env, stdout=subprocess.PIPE, stderr=subprocess.STDOUT,
                               text=True, start_new_session=True)
        try:
            waiting = []
            deadline = time.time() + 120
            while not waiting and time.time() < deadline and job.poll() is None:
                time.sleep(0.2)
                waiting = self.sql("SELECT pid FROM pg_stat_activity WHERE usename = 'etl' AND wait_event_type = 'Lock'")
            assert waiting, "the job never reached " + table
            for (pid,) in waiting:
                self.sql("SELECT pg_terminate_backend(%s)", pid)
            try:
                os.killpg(job.pid, signal.SIGKILL)
            except ProcessLookupError:
                pass
            job.wait()
        finally:
            guard.rollback()
            guard.close()

    # what people find in the morning ------------------------------------------------------------------------------
    def fact(self, where="true", *args):
        rows = self.sql("SELECT line_id, sold_on::text, store, region, article, article_group, qty, gross, vat_rate, net, vat "
                        f"FROM dwh.fact_sales WHERE sold_on > '{HISTORY}' AND ({where}) ORDER BY line_id", *args)
        names = "line_id sold_on store region article article_group qty gross vat_rate net vat".split()
        return [dict(zip(names, row)) for row in rows]

    def daily(self, where="true", *args, url=URL):
        rows = self.sql(f"SELECT day::text, region, lines, qty, gross, net FROM dwh.agg_daily_revenue WHERE day > '{HISTORY}' AND ({where}) "
                        "ORDER BY day, region", *args, url=url)
        return {(day, region): dict(lines=lines, qty=qty, gross=gross, net=net) for day, region, lines, qty, gross, net in rows}

    def rejects(self, night):
        return dict(self.sql("SELECT line_id, reason FROM dwh.rejects WHERE night = %s", str(night)))
