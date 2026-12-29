"""Is harness/cronlike.py cron? The same night is played twice: once by the cron daemon of this machine, with
the crontab of before/ installed for a user whose home directory is the installation, and once by the harness.
Then the tables, the report, the mails and the environment a job sees are compared.

The five lines keep their order and their MAILTO; only their times are moved to the next five minutes, because
nobody waits for one o'clock. A sixth line writes down the environment. One store sends nothing, so the first
line ends with exit code 1 and prints a line.

Needs root (or sudo without a password), cron, and nothing real at /usr/sbin/sendmail. About six minutes.

    CASE34_VERSION=real-cron python3 -m pytest contract
"""
import os
import pwd
import re
import shutil
import subprocess
import sys
import tempfile
import time
from datetime import date, datetime, timedelta

import pytest

sys.path.insert(0, os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "harness"))
import cronlike  # noqa: E402
from data import deliver  # noqa: E402
from etl import CASE, SENDMAIL, Etl  # noqa: E402

USER = "case34etl"
SPOOL = "/tmp/case34-mail"          # where harness/sendmail writes when nobody tells it otherwise
SUDO = [] if os.geteuid() == 0 else ["sudo"]
PROBE = "env | sort > environment.txt; pwd > directory.txt"


def root(*command, **options):
    return subprocess.run(SUDO + list(command), check=True, **options)


def crontab_for(minute):
    """before/crontab with the times of its lines moved to minute, minute + 1, ... and the probe at the end."""
    text, number = [], 0
    with open(os.path.join(CASE, "before", "crontab"), encoding="utf-8") as f:
        for line in f:
            if re.match(r"\s*\d", line):
                at = minute + timedelta(minutes=number)
                line = f"{at.minute} {at.hour} * * * {line.split(None, 5)[5]}"
                number += 1
            text.append(line)
    at = minute + timedelta(minutes=number)
    text.append(f"MAILTO=\"\"\n{at.minute} {at.hour} * * * {PROBE}\n")
    return "".join(text), at


def filtered(environment):
    """Without what the shell itself adds."""
    return sorted(line for line in environment.splitlines() if not re.match(r"(PWD|OLDPWD|SHLVL|_)=", line))


@pytest.fixture(scope="module")
def both():
    day = date.today() - timedelta(days=1)
    base = tempfile.mkdtemp(prefix="case34-cron-")
    os.chmod(base, 0o755)

    # ---- the cron daemon ----
    real = Etl(os.path.join(base, "real"), "before", SPOOL)
    root("rm", "-rf", SPOOL)
    real.reset()
    os.chmod(SPOOL, 0o777)
    deliver(real, day, stores=("01", "02"))
    if os.path.exists("/usr/sbin/sendmail") and "case34" not in open("/usr/sbin/sendmail", errors="replace").read():
        pytest.fail("/usr/sbin/sendmail is a real one; this check would replace it")
    root("install", "-m", "755", SENDMAIL, "/usr/sbin/sendmail")
    try:
        pwd.getpwnam(USER)
    except KeyError:
        root("useradd", "--home-dir", real.home, "--no-create-home", "--shell", "/bin/sh", USER)
    root("usermod", "--home", real.home, USER)
    root("chown", "-R", USER, real.home)
    if subprocess.run(["pgrep", "-x", "cron"], stdout=subprocess.DEVNULL).returncode != 0:
        root("cron")
    daemon = subprocess.run(["ps", "-o", "args=", "-C", "cron"], capture_output=True, text=True).stdout.split()
    print("the daemon:", " ".join(daemon))
    own_path = "-P" not in daemon           # -P: cron does not set PATH and leaves it to the machine
    now = datetime.now()
    text, last = crontab_for(now.replace(second=0, microsecond=0) + timedelta(minutes=2 if now.second > 45 else 1))
    with open(os.path.join(base, "crontab"), "w") as f:
        f.write(text)
    root("crontab", "-u", USER, os.path.join(base, "crontab"))
    try:
        deadline = last.timestamp() + 90
        while not os.path.exists(real.path("directory.txt")):
            assert time.time() < deadline, "the cron daemon did not run the last line"
            time.sleep(2)
        time.sleep(5)
    finally:
        root("crontab", "-u", USER, "-r")
    root("chmod", "-R", "a+rwX", real.home, SPOOL)
    real_state = real.state()
    real_environment = open(real.path("environment.txt")).read(), open(real.path("directory.txt")).read()

    # ---- the harness ----
    mine = Etl(os.path.join(base, "harness"), "before", os.path.join(base, "mail"))
    mine.reset()
    deliver(mine, day, stores=("01", "02"))
    with open(os.path.join(base, "crontab")) as f:
        lines = cronlike.parse(f.name)
    for line in lines:
        process = cronlike.start(line, mine.home, user=USER, own_path=own_path)
        cronlike.finish(process, line, SENDMAIL, user=USER, extra={"ETL_MAIL_SPOOL": mine.spool})
    mine_state = mine.state()
    mine_environment = open(mine.path("environment.txt")).read(), open(mine.path("directory.txt")).read()

    shutil.rmtree(os.path.join(base, "harness"))
    return day, (real, real_state, real_environment), (mine, mine_state, mine_environment)


def test_r01_the_night_ends_with_the_same_tables_and_the_same_report(both):
    day, (_, real, _), (_, mine, _) = both
    assert real.sales == mine.sales and len(real.sales) == 9
    assert real.daily == mine.daily
    assert real.reports == mine.reports and list(real.reports) == [f"daily-{day}.csv"]
    assert real.files == mine.files


def test_r02_the_same_mails_go_to_the_same_people(both):
    _, (_, real, _), (_, mine, _) = both
    assert [(mail.to, mail.subject, mail.body) for mail in real.mails] == \
           [(mail.to, mail.subject, mail.body) for mail in mine.mails]
    assert [mail.to for mail in real.mails] == ["betrieb@example.com", "filialleitung@example.com"]
    assert real.mails[0].body.startswith("fehlt: sales-03-")


def test_r03_a_job_sees_the_same_environment_and_directory(both):
    _, (real_etl, _, real), (mine_etl, _, mine) = both
    assert filtered(real[0]) == filtered(mine[0].replace(mine_etl.home, real_etl.home))
    assert real[1].strip() == real_etl.home and mine[1].strip() == mine_etl.home
    print("\n".join(filtered(real[0])))
