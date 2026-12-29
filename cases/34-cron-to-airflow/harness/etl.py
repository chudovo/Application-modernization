"""The directory /srv/etl of the story, built for one version, and what the tests can see in it."""
import email
import email.policy
import glob
import os
import shutil
import sqlite3
from dataclasses import dataclass, field

CASE = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SENDMAIL = os.path.join(CASE, "harness", "sendmail")
DIRECTORIES = ("incoming", "work", "archive", "reports", "db")


@dataclass
class Mail:
    to: str
    subject: str
    body: str


@dataclass
class State:
    """What other people and jobs find after a night."""
    sales: list = field(default_factory=list)        # (day, store, receipt, time, cents)
    daily: dict = field(default_factory=dict)        # (day, store) -> (receipts, cents)
    reports: dict = field(default_factory=dict)      # file name -> text
    mails: list = field(default_factory=list)
    files: dict = field(default_factory=dict)        # directory -> names
    notes: dict = field(default_factory=dict)        # whatever a scenario wrote down on the way

    def revenue(self, day, store):
        return sum(row[4] for row in self.sales if row[0] == day and row[1] == store)

    def receipts(self, day, store):
        return sorted(row[2] for row in self.sales if row[0] == day and row[1] == store)

    def mails_to(self, recipient):
        return [mail for mail in self.mails if recipient in mail.to]


class Etl:
    def __init__(self, home, scripts, spool):
        self.home, self.scripts, self.spool = home, scripts, spool

    def reset(self):
        """An empty installation: the scripts of the version, the list of stores, empty tables, no mail."""
        for path in (self.home, self.spool):
            if os.path.isdir(path):
                for name in os.listdir(path):
                    full = os.path.join(path, name)
                    shutil.rmtree(full) if os.path.isdir(full) else os.remove(full)
            os.makedirs(path, exist_ok=True)
        shutil.copytree(os.path.join(CASE, self.scripts, "bin"), os.path.join(self.home, "bin"))
        shutil.copytree(os.path.join(CASE, "etc"), os.path.join(self.home, "etc"))
        for name in DIRECTORIES:
            os.makedirs(os.path.join(self.home, name))
        con = sqlite3.connect(self.path("db/sales.db"))
        with open(os.path.join(CASE, "db", "schema.sql")) as f:
            con.executescript(f.read())
        con.close()

    def path(self, name):
        return os.path.join(self.home, name)

    def write(self, name, text):
        """A file appears the way an upload ends: under another name first, then renamed."""
        with open(self.path(name) + ".part", "w", encoding="utf-8") as f:
            f.write(text)
        os.rename(self.path(name) + ".part", self.path(name))

    def set_clock(self, instant):
        self.write(".clock", instant.strftime("%Y-%m-%dT%H:%M:%SZ"))

    def query(self, sql):
        con = sqlite3.connect(self.path("db/sales.db"), timeout=30)
        try:
            return con.execute(sql).fetchall()
        finally:
            con.close()

    def state(self, **notes):
        state = State(notes=notes)
        state.sales = self.query("SELECT day, store, receipt, time, amount_cents FROM sales ORDER BY 1, 2, 3")
        state.daily = {(day, store): (n, cents) for day, store, n, cents in
                       self.query("SELECT day, store, receipts, revenue_cents FROM daily")}
        for path in glob.glob(self.path("reports/*")):
            with open(path, encoding="utf-8") as f:
                state.reports[os.path.basename(path)] = f.read()
        state.mails = read_spool(self.spool)
        for name in ("incoming", "work", "archive"):
            state.files[name] = sorted(os.listdir(self.path(name)))
        return state


def read_spool(spool):
    mails = []
    for path in sorted(glob.glob(os.path.join(spool, "*.eml"))):
        with open(path, "rb") as f:
            message = email.message_from_binary_file(f, policy=email.policy.default)
        mails.append(Mail(str(message["To"]), str(message["Subject"]), message.get_content()))
    return mails
