# Case 34: The nightly jobs of a crontab move to Airflow

Five lines in the crontab of one server have loaded the till exports of three stores every night for years and
mailed a report at six. The same scripts as an Airflow DAG look like an afternoon of work: five lines become five
tasks, the order of the lines becomes the arrows, and failures are retried.

The scripts are small. What they relied on is not in them. cron started the next line whatever the last one had
done. It never started anything twice. It mailed whatever a job printed. It ran on the clock of a server in
Germany. And the gaps between its lines meant two different things. Airflow does none of this unasked.

Sixteen checks describe what the old installation does and run against all versions. The DAG a tutorial leads to
passes six of them, and on one night it reports twice the revenue of a store in a run that is green from the first
task to the last.

| | Before | After |
|---|---|---|
| Scheduler | cron on the server `sales01`, crontab of the user `etl` | Airflow 3.4.1, two DAGs |
| Started at | 01:00, 01:30, 05:30, 05:45, 06:00 on the clock of the server | 01:00 and 05:30 `Europe/Berlin`, written in the DAG |
| Order of the jobs | the gaps between the lines | arrows where a gap was a dependency, a schedule where it was waiting for the stores |
| "Yesterday" | `date` at the moment a script starts | the night the run belongs to |
| A script that fails | the next line starts all the same | the same, as `trigger_rule="all_done"`, after two more attempts |
| A second attempt | never happened | loads nothing twice |
| Mail | whatever a line prints, to the `MAILTO` above it | the report from `report.py`, the output of a failed script from a callback |
| Contract checks passed | 16 of 16 | 16 of 16, after 6 of 16 in the first port |

## What the jobs do

Every evening the tills of the stores write `sales-<store>-<date>.csv` into `incoming/`. In the night the exports
of the day before are moved to `work/`, loaded into the table `sales` and archived. Until five in the morning a
store may send `corrections-<store>-<date>.csv`, a receipt and its new amount. Then the totals of the day are
written to the table `daily`, a file for accounting is written to `reports/`, and the store management gets the
numbers as a mail:

```
Tagesumsatz 01.12.2026

01 Mitte          4 Belege        79,94 EUR
02 Bahnhof        5 Belege       116,50 EUR
03 Südstadt       6 Belege       159,69 EUR
   Summe         15 Belege       356,13 EUR
```

The crontab is all there is about scheduling, order, failures and mail:

```
MAILTO=betrieb@example.com

0    1  *   *   *    bin/fetch.sh
30   1  *   *   *    bin/load.py
30   5  *   *   *    bin/corrections.py
45   5  *   *   *    bin/summarize.py

MAILTO=filialleitung@example.com
0    6  *   *   *    bin/report.py
```

## Layout

```
before/crontab            the five lines
before/bin/               fetch.sh, load.py, corrections.py, summarize.py, report.py
first-port/dags/sales.py  the crontab as one DAG that starts the same scripts
after/dags/sales.py       two DAGs
after/bin/                the scripts as they are now, and notify.py
first-hour/dags/          two lines of the crontab copied into a DAG as they stand
etc/stores.csv, db/       the three stores and the two tables (SQLite)
harness/cronlike.py       starts the lines of a crontab the way cron does
harness/hosts.py          plays a night on cron or on Airflow
harness/fire_times.py     asks the timetable of a DAG when it would start
contract/                 test_contract.py (16), test_platform.py (2), test_difference.py (2),
                          test_first_hour.py (3), test_real_cron.py (3)
scripts/expect.py         green only if exactly the named checks failed
scripts/facts.py          plays four nights and prints the numbers quoted below
```

## How a night is played

Nothing in the checks waits for one o'clock. A night is a list of moments in the order of the clock: the moments
at which the scheduler of a version starts something, and the moments at which a scenario makes something happen,
such as a correction that arrives at ten past four.

For cron the moments are read from the crontab on a server in German time, and `harness/cronlike.py` starts each
line the way cron does. For Airflow the moments come from the timetable of each DAG after it has gone through the
serialization that takes it to the scheduler, and a run is created through the REST API for exactly that moment.
From there on everything is Airflow as installed by `pip`: `airflow standalone` with its scheduler, its
`LocalExecutor`, its task processes, its retries and its callbacks.

Three seams were added for the tests:

- The old scripts read the time through `bin/clock` and `etl.now()`, which take it from the file `.clock` when it
  exists. The harness writes the moment of every start into it. The finished scripts never ask for the time.
- `fetch.sh` waits after each export while the file `.hold` exists. This stands for a slow transfer.
- The DAGs wait five minutes before a second attempt, or the number of seconds in `ETL_TEST_RETRY_DELAY`. The tests
  set 2.

## Is the harness cron?

`test_real_cron.py` answers this on the machine that runs the tests. It installs `before/crontab` for a new user
whose home directory is the installation, with the times of the five lines moved to the next five minutes and
nothing else changed, and lets the cron daemon run the night. Store 03 sends nothing, so the first line prints a
line and ends with exit code 1. Then the harness plays the same night.

Both end with the same rows in both tables, the same report file and the same two mails, with the same recipient,
subject and text. A sixth line writes down the environment a job sees; it is the same in both, variable for
variable.

The comparison found one thing the first version of the harness had wrong. The manual says a job gets
`PATH=/usr/bin:/bin`, and a daemon started by hand gives exactly that. The service file of Ubuntu starts cron with
`-P`, and then cron sets no `PATH` and a job gets the one in `/etc/environment`, through PAM, together with every
other variable in that file and the `LANG` of `/etc/default/locale`. On the build machine that is more than fifty variables
and a `PATH` of sixteen directories. The harness now looks at how the daemon was started and does the same.

## The first hour

Two lines of the crontab copied into `BashOperator(bash_command="bin/fetch.sh")` and
`BashOperator(bash_command="bin/load.py")` fail on the first run, and nobody has to look for the reason:

| Check | What happens | Why |
|---|---|---|
| h01 | `fetch` fails with `TemplateNotFound` for `bin/fetch.sh` | A command that ends in `.sh` is taken for the name of a template file. A space after it is the usual remedy. |
| h02 | `load`: `bin/load.py: No such file or directory`, exit code 127 | cron starts a line in the home directory of the user. `BashOperator` starts it in a temporary directory. |
| h03 | Airflow came up at 10:08:21 UTC, and six seconds later a run for 01:00 of that day began | With `catchup=False` the scheduler still starts the most recent run that is due. Nobody asked for it. |

The third row matters at cutover. On the morning a DAG is switched on, Airflow runs the night that cron has
already run.

## What the first port got wrong

`first-port/dags/sales.py` is what the first hour leaves behind: one DAG with `schedule="0 1 * * *"`, five
`BashOperator` tasks that change into `/srv/etl` and start the old scripts, `fetch >> load >> corrections >>
summarize >> report`, and `retries=2`. On a quiet night it loads every receipt and writes the right report.

| Check | What people see | What cron did that nobody wrote down |
|---|---|---|
| c15 | The export of store 02 is still being uploaded at half past one and complete a minute later. The report shows 8 receipts and 132,84 EUR for store 01, which had 4 receipts and 66,42 EUR (the night as played by `scripts/facts.py`). Every task is green; `load` shows two attempts. | cron never started a script twice, so nobody ever asked what `load.py` does the second time. It loads the exports again that it had loaded before it failed. |
| c11 | The export of store 02 is cut off and stays that way. The four receipts of store 01 are in the table three times. | The same, without the luck of a later success. |
| c09 | Store 03 sends nothing. No report. | `fetch.sh` ends with exit code 1 when an export is missing. cron did not look at exit codes and started the next line half an hour later. An arrow means "only if". |
| c13 | An export cannot be read. No report. | The same. |
| c10 | Nobody is told that the export of store 03 is missing. | `MAILTO`. cron mailed every line a job printed. Airflow keeps it in the log of the task. |
| c12 | Nobody is told which file is broken and in which line. | The same. |
| c04 | The store management gets no report, on any morning. | `report.py` prints the report. That it reached anybody was the work of the second `MAILTO`. |
| c16 | A correction that arrives at ten past four is not in the report. | The four hours between `load.py` and `corrections.py` were not a dependency. They were waiting for the stores. With arrows the corrections are applied minutes after the load. |
| c07 | The night starts at 02:00 German time. | A cron expression in a DAG is read in UTC unless the DAG says otherwise. The crontab was read on the clock of the server. |
| c08 | In summer it starts at 03:00. | The same. |

Ten of sixteen checks fail. On the nights of c09 to c13 Airflow shows a failed run, in red, to whoever opens the
page; nobody is sent anything. The nights of c04, c15 and c16 are green, and c15 is the night with the wrong number
in a report. Nothing here is an error at start, and the DAG passed a trial on a quiet night.

Checks c09 and c13 are one finding, and so are c10 and c12, c11 and c15, c07 and c08.

Two more checks cover what Airflow offers and cron never did:

| Check | What somebody does | First port |
|---|---|---|
| p01 | clears the runs of a night three days later, after repairing a broken export | The scripts ask the clock for "yesterday" and look for the exports of the wrong day. The night stays as broken as it was. |
| p02 | asks for a backfill of two nights that were missed | Both runs work on the day before the backfill. Neither missed day is loaded. |

## What `after/` does about it

- **Two DAGs.** `sales_night` is `fetch >> load` at 01:00. `sales_morning` is `corrections >> summarize >> report`
  at 05:30. Two gaps of the crontab became arrows, and the one that waited for the stores is still a schedule.
- **The time zone is written down.** `CronTriggerTimetable("0 1 * * *", timezone="Europe/Berlin")`.
- **The day comes from the run.** `business_day()` takes the moment a run belongs to, turns it into German time and
  goes back one day. Every script gets the day as an argument and no longer has a default. A run that is cleared a
  week later works on the day it worked on the first time.
- **A failed script does not stop the night.** `load`, `summarize` and `report` have `trigger_rule="all_done"`:
  they start when the task before them has ended, however it ended. This is what cron did, now as a decision.
- **A second attempt is harmless.** `load.py` replaces the rows of a store and day in one transaction and archives
  each export when it is in. `fetch.sh` does not call an export missing that it has fetched before.
  `corrections.py` keeps the corrections of a day and applies all of them on every start.
- **An export that cannot be read no longer stops the ones behind it.** `load.py` reports it, loads the rest and
  ends with exit code 1.
- **Mail is sent where somebody decided it.** `report.py` mails the report to the address the DAG gives it. A task
  that has used up its attempts mails the output of its script to operations, through `on_failure_callback`. A
  task that succeeds on a second attempt mails nothing.
- **The scripts are still scripts.** A task starts `bin/<script> <day>` and fails with what the script printed.
  `before/bin` and `after/bin` differ in 72 added and 42 removed lines, `notify.py` included.

`max_active_runs=1` keeps two nights from running side by side when a DAG is scheduled. A backfill is told
separately how many runs it may start at a time.

## Two differences decided on purpose

`test_difference.py` holds two things the old installation does and the new one does not. The old version passes
both; the workflow expects the new version to fail exactly these two.

| | Before | After |
|---|---|---|
| d01: the transfer of the exports takes forty minutes instead of two | `load.py` starts at half past one and loads what is there. The report shows one store, the other two as "keine Daten", and nobody is told. | `load` starts when `fetch` has ended. All three stores are in the report. |
| d02: an export cannot be read | the stores behind it in the alphabet are not loaded either | they are |

The first is the reason most people give for leaving cron.

## Run it

`before` and `real-cron` need `python3` with `pytest`. The other versions need Python 3.12; the first run installs
Airflow 3.4.1 into `.venv` with the constraints file of the release.

```bash
./run.sh before          # 16 + 2 checks, about two seconds
./run.sh first-port      # fails 10 of 16 and 2 of 2
./run.sh after           # fails the 2 differences, on purpose
./run.sh first-hour
./run.sh real-cron       # root, a cron daemon, nothing real at /usr/sbin/sendmail; six minutes
./run.sh facts after     # the four nights quoted in this file
```

Every run on Airflow starts an installation of its own in a temporary directory, with SQLite as its database.

## What is verified, and what is not

All numbers are from GitHub Actions run 52497713601 (ubuntu-24.04, Python 3.12.16, Airflow 3.4.1 with
`apache-airflow-providers-standard` 1.22.1, cron 3.0pl1 started as `cron -f -P`).

| Check | Result |
|---|---|
| Contract, crontab and old scripts under the harness | 16 / 16 |
| Contract, first port on Airflow | 6 / 16 |
| Contract, finished version on Airflow | 16 / 16 |
| Run again and backfill, first port | 0 / 2 |
| Run again and backfill, finished version | 2 / 2 |
| Differences decided on purpose, old installation | 2 / 2 |
| Differences decided on purpose, finished version | 0 / 2, as intended |
| The first hour | 3 / 3 |
| The harness compared with the cron daemon | 3 / 3 |

The workflow is green only if the first port fails exactly the twelve checks named above and the finished version
fails exactly the two differences.

Not verified:

- **A run the scheduler started on time.** In the contract every run is created through the REST API for the
  moment the timetable names. The only runs the scheduler started by itself are the ones of check h03, and they
  were hours late by design. Nobody watched a DAG start at 01:00.
- **cron on the nights the clocks change.** The harness compared itself with the cron daemon on an ordinary
  day. All five lines lie outside the hour between two and three, and the case says nothing about what cron or
  Airflow do inside it.
- **The clock of the scripts.** The old scripts read the time from a file. That a task of the first port really
  asks for "yesterday" on a machine in UTC while the stores count their days in Germany is modelled by that file and
  the `TZ` of the process, not observed at midnight.
- **A real installation of Airflow.** `airflow standalone`, `LocalExecutor`, SQLite, one machine, no
  authentication. No Celery or Kubernetes executor, no worker that dies, no second scheduler, no deployment of DAG
  files, no upgrade. Where the scripts run when the workers are containers, and how they reach `/srv/etl`, is the
  larger part of a real migration and is not in this case.
- **Mail.** A program that stands in for `sendmail` keeps every message as a file. Nothing was delivered, and
  Airflow's own SMTP notifier was not used.
- **A real crontab.** Five daily lines. No `*/5`, no lists and ranges, no `@reboot`, no `%`, no `flock`, no job
  that overlaps its own next start, no lines that start in the same minute, no system crontab, no anacron.
- **The database.** SQLite and two tables. Nothing here says how the load behaves on a warehouse, or with two
  loads at a time: the backfill of check p02 ran two nights at once against SQLite and passed, which proves little.
- **Other tools.** The findings are about what cron did unasked. Most of them would come back under any scheduler
  that retries and draws arrows, but only Airflow was run.
- **A report that is sent twice.** As the code stands, clearing a run of `sales_morning` mails the report again,
  and so would the unasked run of check h03 on the morning of a cutover. No check covers this, and nobody has
  decided whether it is wanted.
- **Load, cost and operations.** One night takes seconds here. Running Airflow for five lines of crontab is a
  decision this case does not help with.
