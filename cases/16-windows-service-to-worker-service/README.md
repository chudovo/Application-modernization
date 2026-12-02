# Case 16: A Windows service becomes a Worker Service in a container

A Windows service that has watched a folder for years, and the same job as a .NET 10 Worker Service in a Linux
container. The service has no HTTP endpoint and no database. Everything it does, it does to files, so the tests
drive it the way its neighbours do: they put files into a folder, read the files that come out, and stop and start
the service.

Eleven scenarios run against the old service installed as a real Windows service and against the container. One
more test kills the service in the middle of a file. Six container tests cover what a container platform expects
and the Service Control Manager never asked for.

| | Before | After |
|---|---|---|
| Runtime | .NET Framework 4.8, `ServiceBase` | .NET 10, `BackgroundService` |
| Runs as | a Windows service, LocalSystem | a Linux container, user 1654, read-only file system |
| Schedule | `System.Timers.Timer` and a lock against overlapping | `PeriodicTimer`, one pass at a time |
| Stop | `OnStop` finishes the file in progress, however long it takes | SIGTERM: the file goes back to the inbox, the process exits at once |
| After a kill | the file stays in `work`, an empty list in `outbox` | the next start recovers it, the file is processed once |
| Logs | Windows event log | JSON lines on standard output |
| Configuration | `App.config` | environment variables |
| When it cannot work | writes to the event log and stays "Running" | exits with an error code |

## What the service does

An ERP system exports order files into `inbox`: semicolon-separated, Windows-1252, German number format. For each
file the service writes a dispatch list to `outbox`, appends one numbered line to `ledger.csv` and moves the file to
`archive`. A file with a bad line goes to `rejected` together with a text file that names the line. While a file
is being processed it sits in `work`.

```
inbox/export-0007.csv      4711;Müller & Söhne GmbH;3;1.234,50
outbox/export-0007.out.csv 4711;Müller & Söhne GmbH;3.703,50
                           SUMME;;3.703,50
ledger.csv                 23;export-0007.csv;1;3.703,50
```

## Layout

```
before/src/Dispatch.Service/    the Windows service (.NET Framework 4.8)
first-port/                     the service moved into a Worker Service with as few changes as it takes to start
after/src/Dispatch.Worker/      the finished Worker Service
after/Dockerfile                its image
tests/Dispatch.Tests/           Scenarios.cs (11 scenarios and the kill test), ContainerTests.cs (6)
run-container.sh                starts the image under the restrictions the tests assume
```

## Run it

You need the .NET 10 SDK and Docker. From this folder:

```bash
docker build -f after/Dockerfile -t dispatch:after .
./run-container.sh dispatch:after /tmp/dispatch
DISPATCH_DATA=/tmp/dispatch dotnet test tests/Dispatch.Tests
```

The old service needs Windows and an administrator prompt. `C:\Dispatch` is the folder named in `App.config`:

```powershell
dotnet build before/src/Dispatch.Service -c Release
sc.exe create Dispatch binPath= "$PWD\before\src\Dispatch.Service\bin\Release\net48\Dispatch.Service.exe"
sc.exe start Dispatch
$env:DISPATCH_HOST = "windows-service:Dispatch"; $env:DISPATCH_DATA = "C:\Dispatch"
dotnet test tests/Dispatch.Tests --filter Kind=Scenario
```

## What is verified, and what is not

All numbers are from the GitHub Actions run of this folder.

| Check | Where | Result |
|---|---|---|
| 11 scenarios against the old service, installed with `sc create` | Windows Server, LocalSystem | 11 / 11 |
| 11 scenarios against the container | Linux, Docker, restricted | 11 / 11 |
| Killed in the middle of a file, against the container | Linux, Docker | passes |
| Killed in the middle of a file, against the old service | Windows Server | fails: the file stays in `work`, a list of 0 bytes stays in `outbox` |
| 6 container tests against the image | Linux, Docker | 6 / 6 |
| The same tests against the first port | Linux, Docker | 5 / 11 scenarios, kill test fails, 0 / 6 container tests |

Not verified:

- **A network share.** The tests use a folder on the machine that runs Docker. Real inboxes of this kind are SMB or
  NFS shares, where rename, modification times and locks behave differently again. Nothing here was measured on one.
- **A real platform.** Docker on one machine. Kubernetes, its grace period (30 s by default, not 10), eviction and
  rolling updates are not involved. The signals and restrictions used are the ones those platforms apply.
- **More than one copy.** The claim by rename is safe between two copies, the ledger numbering is not. The worker is
  meant to run once. Scaling it out needs the numbering to move into something that can count for several writers.
- **Work with effects outside the folder.** The time each order line takes is simulated with a delay. A real service
  would call another system there. Giving a half-processed file back to the inbox is only correct if that call can
  be repeated.
- **Health probes.** A worker without HTTP has no endpoint to probe. The case relies on the process exiting when it
  cannot work; it does not detect a worker that hangs.

## The first port

`first-port/` is what a careful, minimal port looks like: `ServiceBase` becomes `BackgroundService`, the timer
becomes a loop, the event log becomes `ILogger`, `App.config` becomes `appsettings.json`. `Processor.cs`, the file
that does the work, is the old file with its `using` lines tidied and nothing else changed. It compiles without a
warning, starts, and processes the first test file correctly.

Six of the eleven scenarios fail. None of the six logs an error.

| Scenario | First port on Linux | Why |
|---|---|---|
| Umlauts in customer names | `M�ller & S�hne GmbH` in the list | `Encoding.Default` was Windows-1252 on .NET Framework; on .NET it is UTF-8 everywhere |
| Windows line endings | lines end with `\n` | `WriteLine` uses the line ending of the platform |
| A file named `EXPORT.CSV` | never picked up | `GetFiles("*.csv")` is case-sensitive on Linux |
| Files processed in the order of their names | in no order: 0007, 0012, 0005, 0001, ... in one run | NTFS returns names sorted; ext4 returns them in the order of an internal hash |
| A file the sender is still writing | processed with 2 of its 4 lines | on Windows a file open for writing cannot be moved; on Linux it can |
| Stop in the middle of a long file | killed after 10.1 s, exit code 137; an empty list in `outbox`, the file stuck in `work` | the loop finishes the file first, as `OnStop` did; Docker does not wait |

The old code never asked Windows for any of these. It did not sort, did not lock, did not choose an encoding. The
platform did, and the code came to depend on it without a line that says so.

All six container tests fail as well: the image runs as root, the log is text, the worker stays up when its data
folder is read-only or one of its folders disappears, `docker stop` ends in a kill, and the one test that only
processes a file fails on the umlaut.

## What changed

All of it is in [`after/src/Dispatch.Worker/Processor.cs`](after/src/Dispatch.Worker/Processor.cs),
[`Worker.cs`](after/src/Dispatch.Worker/Worker.cs) and [`Program.cs`](after/src/Dispatch.Worker/Program.cs).

- **Encoding and line endings are named.** `Encoding.GetEncoding(1252)` after registering
  `CodePagesEncodingProvider`, and `NewLine = "\r\n"` on the writer. Numbers are parsed and formatted with an explicit
  `CultureInfo`, not the one of the thread.
- **File names.** `EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive }` and an explicit `OrderBy`.
- **Files still being written.** A file is taken only when it has not been modified for a quiet period (3 s in the
  tests). This is a heuristic, and it is weaker than the Windows lock it replaces: a sender that pauses for longer
  than the quiet period still gets a truncated list. The reliable fix is on the sender's side, writing under a
  temporary name and renaming, and it was outside what this case could change.
- **Stop.** The cancellation token is checked between order lines. On SIGTERM the half-written list is deleted, the
  file goes back to `inbox` and the process exits. In CI `docker stop` returned after 0.1 s with exit code 0. The
  old service took 12.3 s for the same stop, because it finished the file, and the Service Control Manager waited.
- **Kill.** The list is written under a `.tmp` name and renamed when it is complete, so `outbox` never shows half a
  list. At start, `Recover()` looks at `work`: a file the ledger names is archived, any other goes back to `inbox`.
- **Failure.** A missing or read-only data folder ends the process with exit code 1 and one log line that names the
  folder and the user. An unexpected exception in the loop does the same. The default behaviour of
  `BackgroundService` would stop the host and exit with code 0, which a restart policy reads as success.
- **Image.** `runtime:10.0-noble-chiseled-extra`: no shell, a non-root user, and the culture data that German number
  formats need. 201 MB as `docker images` reports it in CI.

## Two things worth saying plainly

- **The kill test found a gap in the old service, not in the port.** Killed in the middle of a file, the Windows
  service leaves the file in `work`, where nothing looks for it again, and an empty list in `outbox`, where the
  receiving system collects it. On a server that is restarted on a maintenance window this may never have happened.
  A container platform stops and replaces processes as a matter of routine, and what was a rare accident becomes a
  weekly event.
- **The quiet period makes the new worker slower.** The old service picked a file up within its half-second poll.
  The new one waits three seconds longer for every file, because on Linux it cannot know otherwise that the sender
  has finished.

## Write-up

- English: https://legacymodernizationhub.com/cases/windows-service-to-worker-service-container/
- Deutsch: https://legacy-modernisierung.de/fallbeispiele/windows-dienst-zu-worker-service-container/
