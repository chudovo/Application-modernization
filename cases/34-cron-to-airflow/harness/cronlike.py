"""Starts the lines of a crontab the way cron starts them, at moments the caller chooses.

What is modelled, and compared with the cron daemon of the machine in contract/test_real_cron.py:
- a line is started with /bin/sh -c in the home directory of the user;
- the environment is HOME, LOGNAME, PATH=/usr/bin:/bin, SHELL=/bin/sh, what the crontab sets, and what the machine
  has in /etc/environment and /etc/default/locale (on Debian and Ubuntu cron gets these two through PAM);
  a daemon started with -P takes PATH from there as well;
- the exit code is not looked at, and the next line is started whatever the last one did;
- whatever a line prints, on either stream, is mailed to the MAILTO that stands above it; no output, no mail.

Not modelled: lists, ranges and steps in the time fields, @reboot and the like, % in a command, and what cron does
when the clock is changed. The crontab of this case needs none of them."""
import getpass
import os
import socket
import subprocess
from dataclasses import dataclass
from datetime import datetime
from zoneinfo import ZoneInfo


@dataclass
class Line:
    minute: int
    hour: int
    command: str
    environment: dict

    def instant(self, date, zone):
        """The moment this line starts on a date, on a server in that time zone."""
        return datetime(date.year, date.month, date.day, self.hour, self.minute, tzinfo=ZoneInfo(zone))


def parse(path):
    lines, environment = [], {}
    with open(path, encoding="utf-8") as f:
        for text in f:
            text = text.strip()
            if not text or text.startswith("#"):
                continue
            first = text.split(None, 1)[0]
            if "=" in first and not first[0].isdigit() and first[0] != "*":
                name, _, value = text.partition("=")
                environment[name.strip()] = value.strip().strip('"')
                continue
            minute, hour, day, month, weekday, command = text.split(None, 5)
            if (day, month, weekday) != ("*", "*", "*"):
                raise ValueError("only daily lines are modelled: " + text)
            lines.append(Line(int(minute), int(hour), command, dict(environment)))
    return lines


def machine_wide():
    """KEY=value lines of the two files pam_env reads for cron."""
    found = {}
    for path in ("/etc/environment", "/etc/default/locale"):
        if os.path.exists(path):
            with open(path, encoding="utf-8") as f:
                for text in f:
                    name, equals, value = text.strip().partition("=")
                    if equals and not name.startswith("#"):
                        found[name.replace("export ", "").strip()] = value.strip().strip('"')
    return found


def environment_of(line, home, user, own_path=True):
    """own_path=False is a daemon started with -P, which leaves PATH to the machine."""
    env = machine_wide()
    env.update({"HOME": home, "LOGNAME": user, "SHELL": "/bin/sh"})
    if own_path or "PATH" not in env:
        env["PATH"] = "/usr/bin:/bin"
    env.update(line.environment)
    return env


def start(line, home, user=None, extra=None, own_path=True):
    env = environment_of(line, home, user or getpass.getuser(), own_path)
    env.update(extra or {})
    return subprocess.Popen(["/bin/sh", "-c", line.command], cwd=home, env=env, stdin=subprocess.DEVNULL,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT)


def finish(process, line, sendmail, user=None, extra=None):
    """Waits for a started line and mails its output, as cron does. Returns the exit code for the caller's eyes."""
    output = process.communicate()[0]
    recipient = line.environment.get("MAILTO", user or getpass.getuser())
    if output and recipient:
        user = user or getpass.getuser()
        head = ("From: root (Cron Daemon)\nTo: %s\nSubject: Cron <%s@%s> %s\n"
                "MIME-Version: 1.0\nContent-Type: text/plain; charset=UTF-8\nContent-Transfer-Encoding: 8bit\n\n"
                % (recipient, user, socket.gethostname().split(".")[0], line.command))
        subprocess.run([sendmail, "-i", "-FCronDaemon", "-B8BITMIME", "-oem", recipient],
                       input=head.encode() + output, env=dict(os.environ, **(extra or {})), check=True)
    return process.returncode
