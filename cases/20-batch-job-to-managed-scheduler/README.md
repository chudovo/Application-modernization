# Case 20: A nightly batch job moves from Task Scheduler to a managed scheduler

A console program that Windows Task Scheduler has started every night at 00:30 for years, and the same job as a
container that a Kubernetes CronJob starts. The job bills the orders delivered the day before: one invoice per
order, numbered without gaps, and a file for accounting.

The code of such a job is small. What it relied on is not in the code: one server, one clock in German time, a
disk that is still there the next night, and a scheduler that never starts a second copy. A managed scheduler
promises none of this. It starts a run at least once, on a machine that did not exist a minute ago, with the clock
in UTC, and it learns how the run went from the exit code.

Twelve scenarios describe what the old job does and run against both versions. Three platform tests and four
container tests cover what the new scheduler does and the old one never did. A script runs the CronJob manifest on
a Kubernetes cluster.

| | Before | After |
|---|---|---|
| Runtime | .NET Framework 4.8 console program | .NET 10 console program in a Linux container |
| Started by | Windows Task Scheduler, daily at 00:30 | Kubernetes CronJob, `30 0 * * *`, `timeZone: Europe/Berlin` |
| "Yesterday" | `DateTime.Now` of the server, `delivered_at::date` in the session time zone of the database | computed in `Europe/Berlin`, compared as moments in time |
| Which days are due | `C:\Billing\state\last-run.txt` | a table in the database |
| A second copy | never started: Task Scheduler ignores a start while the task runs | may be started; the copy finds a lock in the database and exits |
| Killed in the middle | one order billed twice by the next run | the next run carries on, every order billed once |
| A failed run | written to `nightly.log`, exit code 0 | exit code 1, retried, the Job ends as `Failed` |
| Logs | a file on the server | JSON lines on standard output |

## What the job does

For every order with the status `delivered` and a delivery time on the day before, the job creates an invoice with
net, 19 % VAT and gross, gives it the next number of the year (`2026-000042`) and marks the order. Then it writes
`invoices-2026-12-01.csv` for accounting, also when the day had no deliveries. If a night was missed, the next run
bills the days in between.

```
orders       7 | delivered | 2026-12-01 16:02 Europe/Berlin
invoices     2026-000044 | order 7 | 2026-12-01 | 64.97 | 12.34 | 77.31
export       invoices-2026-12-01.csv:  2026-000044;7;Müller & Söhne GmbH;64.97;12.34;77.31
```

## Layout

```
db/schema.sql                     the tables as they have been for years
before/src/Billing.Nightly/       the old job (.NET Framework 4.8)
first-port/                       the same code on .NET 10, a Dockerfile and a CronJob with one line of schedule
after/src/Billing.Nightly/        the finished job
after/db/migrate.sql              one constraint and one table, applied at cutover
after/k8s/cronjob.yaml            the CronJob and the volume for the export
after/Dockerfile                  its image
tests/Billing.Tests/              Scenarios.cs (12), PlatformTests.cs (3), ContainerTests.cs (4)
k8s/verify.sh                     runs the manifest on a kind cluster: five checks
expect-passed.sh                  checks that the first port fails exactly the tests named below
```

Both versions read the current time from `BILLING_NOW` when it is set, and wait `BILLING_ORDER_DELAY_MS` on every
order. These are the two seams added for the tests. The first replaces the clock. The second stands for the work a
real job does per order, such as rendering a PDF.

## Run it

You need the .NET 10 SDK, Docker and a PostgreSQL 17 with a database `billing` owned by a user `billing`
(password `billing`) on localhost. From this folder:

```bash
docker build -f after/Dockerfile -t billing:after .
BILLING_MIGRATION=after/db/migrate.sql dotnet test tests/Billing.Tests
```

On a Kubernetes cluster (the script was written for [kind](https://kind.sigs.k8s.io/)):

```bash
kind create cluster && kind load docker-image billing:after
./k8s/verify.sh
```

The old job needs Windows. `C:\Billing` and the connection string are in `App.config`. The server and the database
are set to German time, as they were:

```powershell
tzutil /s "W. Europe Standard Time"
psql -U postgres -c "ALTER DATABASE billing SET timezone TO 'Europe/Berlin'"
dotnet build before/src/Billing.Nightly -c Release
$env:BILLING_HOST = "exe:$PWD\before\src\Billing.Nightly\bin\Release\net48\Billing.Nightly.exe"
$env:BILLING_DATA = "C:\Billing"
dotnet test tests/Billing.Tests --filter Kind=Scenario
```

## What is verified, and what is not

All numbers are from GitHub Actions run 48035457405 of this folder.

| Check | Where | Result |
|---|---|---|
| 12 scenarios against the old job | Windows Server, PostgreSQL 17, clock and database in German time | 12 / 12 |
| The old job registered in Task Scheduler and started twice in a row | Windows Server, task run as SYSTEM | one copy runs, 20 invoices for 20 orders |
| 12 scenarios against the finished image, a new container for every run | Linux, Docker, clock and database in UTC | 12 / 12 |
| 3 platform tests and 4 container tests against the finished image | Linux, Docker | 3 / 3 and 4 / 4 |
| 5 checks of the CronJob manifest | Kubernetes 1.37 in kind | 5 / 5 |
| 12 scenarios against the first port | Linux, Docker | 1 / 12 |
| The same with `TZ=Europe/Berlin` set on the container | Linux, Docker | 7 / 12 |
| Platform and container tests against the first port | Linux, Docker | 0 / 3 and 0 / 4 |
| 3 platform tests against the old job, for the record | Windows Server | 0 / 3 |

The five Kubernetes checks: a Job made from the CronJob bills yesterday and completes; two Jobs started at the same
moment both complete and every order is billed once; a pod deleted in the middle of the run is replaced by the Job
and every order is billed once; with the schedule set to every minute, the controller starts a run by itself and
holds the next one back during the 93 seconds it takes (event `JobAlreadyActive`), then starts it in the second the
first one completes; a run that cannot reach the database ends as a `Failed` Job
after four pods.

Not verified:

- **A managed service.** kind is Kubernetes in a container on one machine. No run took place on AKS, EKS or GKE,
  and none on the schedulers that are not Kubernetes: Azure Container Apps jobs, Amazon EventBridge Scheduler with
  ECS tasks, Google Cloud Scheduler with Cloud Run jobs. The tests imitate what all of them have in common: a new
  container for every run, start at least once, UTC, stop by SIGTERM, success by exit code. How each of them
  spells time zones, retries and overlap is in their documentation and was not run here.
- **A missed schedule on the side of the scheduler.** `startingDeadlineSeconds` is set and was never exercised: the
  controller was not stopped over a schedule. What is tested is the side of the job: a night without a run is made
  up for by the next run.
- **A node that disappears.** The pod was deleted through the API, which sends SIGTERM. A kill was tested with
  Docker only.
- **The export volume.** On kind the claim is a folder on the node, and the Kubernetes checks do not read the file
  from it. The Docker tests do. A cluster with more than one node needs a file share or object storage that every
  node can reach.
- **A connection pooler.** The lock is a session-level advisory lock. Behind PgBouncer in transaction mode it does
  not hold. The unique constraint still does.
- **The day the clocks go forward.** Summer, winter and the 25-hour day in October are scenarios. The 23-hour day
  in March is not.
- **Volume.** At most 40 orders per run. Nothing here says how long a real night takes.
- **Alerting.** The Job ends as `Failed`. Nothing in this case tells a person.

## The first port

`first-port/` is what a careful, minimal port looks like. The three source files move to .NET 10 with their logic
untouched. `App.config` becomes environment variables, the log file becomes standard output, the export folder
becomes a mounted volume because accounting collects from it. The line from Task Scheduler becomes
`schedule: "30 0 * * *"`. It builds without a warning and bills a day correctly when started by hand in the
morning.

Started the way the scheduler starts it, at 00:30 German time in a new container, it passes one scenario of twelve:
the one in which the run starts hours late.

| | Scenarios passing |
|---|---|
| Old job on its server | 12 of 12 |
| First port | 1 of 12 |
| First port with `TZ=Europe/Berlin` | 7 of 12 |
| Finished job | 12 of 12 |

In the twelve scenarios no run of the first port logs an error or ends with an exit code other than 0.

| Scenario | First port | Why |
|---|---|---|
| Every scenario at 00:30 | bills 30 November, not 1 December | the container's clock is UTC: at 00:30 in Germany it is still the day before, and "yesterday" is one day early |
| The day ends at midnight in Germany (winter, summer, 25-hour day) | with `TZ` set: an order delivered ten minutes after midnight is billed a day early, the one from the midnight before never | `delivered_at::date` uses the time zone of the database session; the old database server ran in German time, a new one runs in UTC |
| A second run in the same night | the export file of the day is overwritten with the header only | the file that says "this day is done" was in the container that no longer exists |
| A missed night | the day in between is never billed | the same file |

`TZ=Europe/Berlin` is the obvious repair and it fixes the first row only. It also depends on the base image. On
`runtime:10.0` the variable works. On `runtime:10.0-noble-chiseled`, which has no time zone database, the same
variable is accepted and ignored: in CI the job logged `11:03:09` with the data and `10:03:09` without, at the
same second.

The `timeZone` field of a CronJob does not help here either. It decides when the pod starts. The clock inside the
pod stays in UTC.

The platform tests, with `TZ` set so that the port gets as far as billing:

| Test | First port | Old job, for the record |
|---|---|---|
| P1 A second run started while the first is still going | 35 invoices for 20 orders | 34 invoices for 20 orders |
| P2 Killed in the middle and started again | 21 invoices for 20 orders, 15 lines in the export | 21 invoices for 20 orders, 15 lines in the export |
| P3 The database cannot be reached | exit code 0 | exit code 0 |

P1 depends on timing, and its numbers differ from run to run. Each copy takes `MAX(number) + 1`. When both do so
in the same instant, one of them dies on the unique index of the invoice number.

The container tests all fail: the image runs as root, the log is text, an unreachable database ends with exit code
0. On SIGTERM the process ends within 0.5 s with exit code 143, in the middle of an order:
one invoice is left without the mark on its order, and the next run bills that order again, 21 invoices for 20 orders.

## What changed

All of it is in [`NightlyRun.cs`](after/src/Billing.Nightly/NightlyRun.cs),
[`Options.cs`](after/src/Billing.Nightly/Options.cs), [`Export.cs`](after/src/Billing.Nightly/Export.cs),
[`Program.cs`](after/src/Billing.Nightly/Program.cs), [`migrate.sql`](after/db/migrate.sql) and
[`cronjob.yaml`](after/k8s/cronjob.yaml).

- **The business day is named.** The job computes the start of a day in `Europe/Berlin` and passes two moments in
  time to the query. Neither the clock of the container nor the time zone of the database session takes part. The
  image is `runtime:10.0-noble-chiseled-extra` because the plain chiseled image has no time zone database. On that
  image the job ends with exit code 1 and a message that names the zone, which CI records.
- **The state moved into the database.** A table `billing_runs` holds the days that are done. The days that are due
  are read from it, not from a file and not from the hour at which the run starts. At cutover the date in
  `last-run.txt` has to be carried over once; the migration says how.
- **One invoice and its mark are one transaction.** The old job inserted the invoice, did its work and then marked
  the order, each statement on its own. A run that died in between left an invoice that the next run did not know
  about.
- **One run at a time, and a rule that holds if that fails.** The job takes an advisory lock for its session; a
  second copy logs "Another run holds the lock" and exits with code 0. The migration adds `UNIQUE (order_id)` to
  the invoices. `concurrencyPolicy: Forbid` is set as well. It does not cover a Job started by hand, and the Kubernetes
  documentation says that a CronJob may in some circumstances create two Jobs for one schedule, or none.
- **The export is written from the database.** The file lists the invoices of the day, not the invoices this run
  created, and is written under a temporary name and renamed. A run that carries on after an interrupted one
  writes the same complete file.
- **SIGTERM.** The job stops between two orders and exits with code 143. In CI the stop took 0.6 s.
  The exit code matters: 0 would tell the scheduler that the night is done. In the Kubernetes check the Job
  started a second pod after the first was deleted, and that pod billed the remaining 31 of 40 orders.
- **Exit codes and logs.** 0 when every day up to yesterday is billed, 1 for any failure, with one JSON line that
  says why. The driver's attempt to load a Kerberos library is switched off, because on this image it printed two
  lines of plain text into the log for every connection.
- **`Forbid` postpones, it does not drop.** In the Kubernetes check the controller held the next run back while
  the first was going and started it when the first had completed. A run can therefore start late, right after
  another one. The job does not care, because it reads the days that are due from the table.
- **The manifest.** `timeZone`, `concurrencyPolicy: Forbid`, `startingDeadlineSeconds`, `backoffLimit: 3`,
  `activeDeadlineSeconds`, `restartPolicy: Never`, a non-root user and a read-only root file system. Each line has
  a comment that says what it replaces.

## Three things worth saying plainly

- **The old job was never safe to start twice or to kill. It was never asked to be.** Run directly, without Task
  Scheduler in front of it, the old program fails all three platform tests. Under Task Scheduler it holds: the
  default setting of a task is to ignore a start while the task is running, and CI shows one copy running and 20
  invoices for 20 orders after two starts in a row. The guarantee was real. It lived in a checkbox, not in the
  code, and it does not move with the code.
- **"Last Run Result: 0x0" never meant that the night was billed.** The old program catches every exception, writes
  it to its log file and returns. Task Scheduler showed success for a night in which the database was down. On the
  old server somebody read the log file. On a platform that retries and alerts on exit codes, this one habit would
  have disabled both.
- **A copy that finds the lock exits with code 0.** The scheduler then records a successful run that did nothing.
  That is the intended outcome, since the night is being billed by the other copy. Whoever counts successful Jobs
  as billed nights should count the `Day billed` log lines instead.

## Write-up

- English: https://legacymodernizationhub.com/cases/batch-job-to-kubernetes-cronjob/
- Deutsch: https://legacy-modernisierung.de/fallbeispiele/batch-job-zu-kubernetes-cronjob/
