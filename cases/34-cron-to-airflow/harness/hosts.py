"""The two machines a version can run on, behind one interface.

A night is played as a list of moments in the order of the clock: the moments at which the scheduler of the
version starts something, and the moments at which the scenario makes something happen (a file arrives). At
every moment the file .clock is set, which is all the old scripts know about the time. Nothing waits for the
real clock.

For cron the moments come from the crontab, read on a server in German time. For Airflow they come from the
timetable of each DAG (harness/fire_times.py), and a run is started through the REST API for exactly that
moment; the scheduler, the executor and the task processes are the real ones."""
import json
import os
import signal
import socket
import subprocess
import sys
import tempfile
import time
import urllib.error
import urllib.request
from datetime import datetime, timedelta, timezone
from zoneinfo import ZoneInfo

from cronlike import finish, parse, start
from etl import CASE, SENDMAIL, Etl

ZONE = "Europe/Berlin"
UTC = timezone.utc


def local(date, hhmm):
    hour, minute = hhmm.split(":")
    return datetime(date.year, date.month, date.day, int(hour), int(minute), tzinfo=ZoneInfo(ZONE))


def task_of(command):
    return os.path.basename(command.split()[0]).split(".")[0]


class CronHost:
    """The server sales01: the crontab of before/ started by harness/cronlike.py."""
    name = "before"

    def __init__(self, base):
        self.etl = Etl(os.path.join(base, "srv", "etl"), "before", os.path.join(base, "mail"))
        self.lines = parse(os.path.join(CASE, "before", "crontab"))
        self.waiting = []

    def start(self):
        self.etl.reset()

    def stop(self):
        pass

    def start_of_night(self, date):
        return min(line.instant(date, ZONE) for line in self.lines).astimezone(UTC)

    def night(self, date, arrivals=(), on_failure=None, slow=None):
        events = [(line.instant(date, ZONE), n, line) for n, line in enumerate(self.lines)]
        events += [(local(date, hhmm), 100 + n, action) for n, (hhmm, action) in enumerate(arrivals)]
        job_env = {"TZ": ZONE}                                  # stands for /etc/localtime of the server
        mail_env = {"ETL_MAIL_SPOOL": self.etl.spool}
        for instant, _, what in sorted(events, key=lambda event: event[:2]):
            self.etl.set_clock(instant)
            if callable(what):
                what()
                continue
            process = start(what, self.etl.home, user="etl", extra=job_env)
            if slow and task_of(what.command) in slow:
                slow[task_of(what.command)]()                   # returns when the job is where the scenario wants it
                self.waiting.append((process, what))
                continue
            code = finish(process, what, SENDMAIL, user="etl", extra=mail_env)
            if code and on_failure and task_of(what.command) in on_failure:
                on_failure[task_of(what.command)]()

    def release(self):
        """Lets a slow job go on and waits until it has ended."""
        os.remove(self.etl.path(".hold"))
        for process, line in self.waiting:
            finish(process, line, SENDMAIL, user="etl", extra={"ETL_MAIL_SPOOL": self.etl.spool})
        self.waiting = []


class AirflowHost:
    """An Airflow installation of its own: `airflow standalone` with the DAGs of one version."""

    def __init__(self, name, base, dags, scripts):
        self.name, self.base = name, base
        self.dags_folder = os.path.join(CASE, dags)
        self.etl = Etl(os.path.join(base, "srv", "etl"), scripts, os.path.join(base, "mail"))
        self.process, self.token, self.fire, self.waiting, self.first_runs = None, None, {}, [], {}
        self.airflow = os.environ.get("AIRFLOW_BIN", os.path.join(os.path.dirname(sys.executable), "airflow"))
        with socket.socket() as s:
            s.bind(("127.0.0.1", 0))
            self.port = s.getsockname()[1]
        self.env = dict(os.environ)
        self.env.pop("TZ", None)                                # the machine Airflow runs on is in UTC, like most
        self.env.update(
            PATH=os.path.dirname(self.airflow) + os.pathsep + self.env.get("PATH", ""),     # standalone starts `airflow`
            AIRFLOW_HOME=os.path.join(base, "airflow"),
            AIRFLOW__CORE__DAGS_FOLDER=self.dags_folder,
            AIRFLOW__CORE__LOAD_EXAMPLES="False",
            AIRFLOW__CORE__DAGS_ARE_PAUSED_AT_CREATION="False",
            AIRFLOW__CORE__SIMPLE_AUTH_MANAGER_ALL_ADMINS="True",
            AIRFLOW__API__PORT=str(self.port),
            ETL_HOME=self.etl.home,
            ETL_SENDMAIL=SENDMAIL,
            ETL_MAIL_SPOOL=self.etl.spool,
            ETL_TEST_RETRY_DELAY="2",
        )

    # ---- the installation ----

    def start(self):
        self.etl.reset()
        os.makedirs(self.env["AIRFLOW_HOME"], exist_ok=True)
        subprocess.run([self.airflow, "db", "migrate"], env=self.env, check=True, stdout=subprocess.DEVNULL,
                       stderr=subprocess.DEVNULL)
        self.started = datetime.now(UTC)
        self.log = open(os.path.join(self.base, "airflow.log"), "w")
        self.process = subprocess.Popen([self.airflow, "standalone"], env=self.env, stdout=self.log,
                                        stderr=subprocess.STDOUT, start_new_session=True)
        self.dag_ids = sorted(self.fire_times(datetime(2026, 12, 2).date()))
        deadline = time.time() + 180
        while True:
            try:
                self.token = self.call("GET", "/auth/token", api="")["access_token"]
                if sorted(d["dag_id"] for d in self.call("GET", "/dags")["dags"]) == self.dag_ids:
                    break
            except (OSError, KeyError, RuntimeError, urllib.error.URLError):
                pass
            if time.time() > deadline or self.process.poll() is not None:
                raise RuntimeError("Airflow did not come up, see " + self.log.name)
            time.sleep(1)
        # Nobody has asked for a run yet, and the scheduler starts one for each DAG all the same: see first_runs.
        for dag_id in self.dag_ids:
            while not self.runs(dag_id) or any(run["state"] in ("queued", "running") for run in self.runs(dag_id)):
                if time.time() > deadline:
                    raise RuntimeError("the first runs did not end")
                time.sleep(1)
            self.first_runs[dag_id] = self.runs(dag_id)
        self.etl.reset()

    def stop(self):
        """Ends every process of this installation. `airflow standalone` leaves its scheduler and the workers of
        the executor behind when it is told to stop, so they are found by their AIRFLOW_HOME."""
        if not self.process:
            return
        for sig in (signal.SIGTERM, signal.SIGKILL):
            mine = self.processes()
            for pid in mine:
                try:
                    os.kill(pid, sig)
                except ProcessLookupError:
                    pass
            if not mine:
                break
            time.sleep(8 if sig == signal.SIGTERM else 0)
        self.process.wait()
        self.log.close()

    def processes(self):
        """Every process that has this AIRFLOW_HOME, is in the session of `airflow standalone` or descends from it."""
        wanted, parents, found = f"AIRFLOW_HOME={self.env['AIRFLOW_HOME']}".encode(), {}, set()
        for pid in map(int, filter(str.isdigit, os.listdir("/proc"))):
            try:
                with open(f"/proc/{pid}/stat") as f:
                    fields = f.read().rsplit(")", 1)[1].split()
                parents[pid] = int(fields[1])
                with open(f"/proc/{pid}/environ", "rb") as f:
                    if int(fields[3]) == self.process.pid or wanted in f.read().split(b"\0"):
                        found.add(pid)
            except (OSError, IndexError):
                pass
        grew = True
        while grew:
            more = {pid for pid, parent in parents.items() if parent in found or parent == self.process.pid}
            grew = not more <= found
            found |= more
        return found - {os.getpid()}

    def call(self, method, path, body=None, api="/api/v2"):
        request = urllib.request.Request(f"http://127.0.0.1:{self.port}{api}{path}", method=method,
                                         data=None if body is None else json.dumps(body).encode())
        request.add_header("Content-Type", "application/json")
        if self.token:
            request.add_header("Authorization", "Bearer " + self.token)
        try:
            with urllib.request.urlopen(request, timeout=30) as response:
                return json.loads(response.read() or b"{}")
        except urllib.error.HTTPError as error:
            raise RuntimeError(f"{method} {path}: {error.code} {error.read().decode()[:500]}") from None

    def runs(self, dag_id):
        return self.call("GET", f"/dags/{dag_id}/dagRuns?limit=100")["dag_runs"]

    def task_instances(self, dag_id, run_id):
        return self.call("GET", f"/dags/{dag_id}/dagRuns/{run_id}/taskInstances")["task_instances"]

    def task_log(self, dag_id, run_id, task_id, attempt=1):
        path = os.path.join(self.env["AIRFLOW_HOME"], "logs", f"dag_id={dag_id}", f"run_id={run_id}",
                            f"task_id={task_id}", f"attempt={attempt}.log")
        with open(path, encoding="utf-8") as f:
            return f.read()

    # ---- when the scheduler would start what ----

    def fire_times(self, *dates):
        missing = [str(date) for date in dates if str(date) not in self.fire]
        if missing:
            python = os.path.join(os.path.dirname(self.airflow), "python")
            out = subprocess.run([python, os.path.join(CASE, "harness", "fire_times.py"), self.dags_folder, *missing],
                                 env=self.env, capture_output=True, text=True)
            lines = [line for line in out.stdout.splitlines() if line.startswith("FIRE ")]
            if not lines:
                raise RuntimeError(out.stdout[-2000:] + out.stderr[-2000:])
            self.fire.update(json.loads(lines[-1][5:]))
        answer = self.fire[str(dates[0])]
        return {dag_id: [datetime.fromisoformat(m.replace("Z", "+00:00")) for m in moments]
                for dag_id, moments in answer.items()}

    def start_of_night(self, date):
        return min(moment for moments in self.fire_times(date).values() for moment in moments)

    # ---- a night ----

    def night(self, date, arrivals=(), on_failure=None, slow=None):
        events = [(moment, n, dag_id) for n, (dag_id, moments) in enumerate(sorted(self.fire_times(date).items()))
                  for moment in moments]
        events += [(local(date, hhmm), 100 + n, action) for n, (hhmm, action) in enumerate(arrivals)]
        for instant, _, what in sorted(events, key=lambda event: event[:2]):
            self.etl.set_clock(instant)
            if callable(what):
                what()
                continue
            run_id = f"night-{date}"
            self.call("POST", f"/dags/{what}/dagRuns", {
                "dag_run_id": run_id, "logical_date": instant.astimezone(UTC).strftime("%Y-%m-%dT%H:%M:%SZ")})
            tasks = {task["task_id"] for task in self.task_instances(what, run_id)}
            if slow and tasks & set(slow):
                for task in tasks & set(slow):
                    slow[task]()
                self.waiting.append((what, run_id))
                continue
            self.wait(what, run_id, on_failure)

    def wait(self, dag_id, run_id, on_failure=None, timeout=300):
        """Until the run has ended. on_failure: what the scenario does once a task has failed for the first time
        and waits for its next attempt."""
        told, deadline = set(), time.time() + timeout
        while True:
            state = self.call("GET", f"/dags/{dag_id}/dagRuns/{run_id}")["state"]
            if state in ("success", "failed"):
                return state
            for task in self.task_instances(dag_id, run_id) if on_failure else ():
                if task["task_id"] in on_failure and task["state"] == "up_for_retry" and task["task_id"] not in told:
                    told.add(task["task_id"])
                    on_failure[task["task_id"]]()
            if time.time() > deadline:
                raise RuntimeError(f"{dag_id} {run_id} still {state}")
            time.sleep(0.3)

    def release(self):
        os.remove(self.etl.path(".hold"))
        for dag_id, run_id in self.waiting:
            self.wait(dag_id, run_id)
        self.waiting = []

    # ---- what cron never offered ----

    def rerun(self, date, at):
        """Somebody clears the runs of a night, days later."""
        self.etl.set_clock(at)
        for _, dag_id in sorted((moments[0], dag_id) for dag_id, moments in self.fire_times(date).items()):
            self.call("POST", f"/dags/{dag_id}/dagRuns/night-{date}/clear", {"dry_run": False})
            self.wait(dag_id, f"night-{date}")

    def backfill(self, first, last, at):
        """Somebody asks for the nights from first to last, which never ran. Two runs at a time."""
        self.etl.set_clock(at)
        begin = datetime(first.year, first.month, first.day, tzinfo=ZoneInfo(ZONE)).astimezone(UTC)
        end = (datetime(last.year, last.month, last.day, tzinfo=ZoneInfo(ZONE)) + timedelta(hours=12)).astimezone(UTC)
        for _, dag_id in sorted((moments[0], dag_id) for dag_id, moments in self.fire_times(first).items()):
            backfill = self.call("POST", "/backfills", {
                "dag_id": dag_id, "from_date": begin.strftime("%Y-%m-%dT%H:%M:%SZ"),
                "to_date": end.strftime("%Y-%m-%dT%H:%M:%SZ"), "max_active_runs": 2, "reprocess_behavior": "none"})
            deadline = time.time() + 300
            while not self.call("GET", f"/backfills/{backfill['id']}")["completed_at"]:
                if time.time() > deadline:
                    raise RuntimeError("backfill did not end")
                time.sleep(0.5)


def host(version, base=None):
    base = base or tempfile.mkdtemp(prefix="case34-")
    if version == "before":
        return CronHost(base)
    if version == "first-port":
        return AirflowHost(version, base, "first-port/dags", "before")
    if version == "after":
        return AirflowHost(version, base, "after/dags", "after")
    if version == "first-hour":
        return AirflowHost(version, base, "first-hour/dags", "before")
    raise ValueError(version)
