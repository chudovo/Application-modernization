#!/usr/bin/env python3
"""Sends a mail through the sendmail of the machine: notify.py RECIPIENT SUBJECT < text
cron did this for every line that printed something. Now it is done where somebody decided it."""
import os
import subprocess
import sys
from email.message import EmailMessage


def send(recipient, subject, text):
    message = EmailMessage()
    message["From"] = os.environ.get("ETL_MAIL_FROM", "etl@example.com")
    message["To"] = recipient
    message["Subject"] = subject
    message.set_content(text)
    subprocess.run([os.environ.get("ETL_SENDMAIL", "/usr/sbin/sendmail"), "-t", "-i"],
                   input=message.as_bytes(), check=True)


if __name__ == "__main__":
    send(sys.argv[1], sys.argv[2], sys.stdin.read())
