# Case 27: Infrastructure as code for a server that was built by hand

One host with three containers: nginx in front, an order service, PostgreSQL behind it. It was set up in
2021 by following a wiki page, and then it was kept alive for four years: an upload limit after scanned
delivery notes were rejected, a restart policy after a night without the shop, a closed database port after
an audit, a memory limit after the kernel killed PostgreSQL. Eight such fixes were typed on the server. None
of them reached the wiki page.

The case puts this server under Terraform. Not a new server that looks like it: the one that runs, with its
data, taken over by `import` blocks and changed in place.

It starts with a contract: thirteen checks written by looking at the running server, not at its description.
The server built by hand passes all thirteen. The wiki page, followed to the letter on an empty machine,
passes four. A first port is kept in the repository: the wiki page written as Terraform, one resource per
command. `terraform apply` ends with `Apply complete! Resources: 7 added` and it also passes four of thirteen,
but not the same four as the wiki page. On the old server, started on the volume that is already there, the
same files pass eight. One configuration, two machines, two results: the thing infrastructure as code is
bought to prevent.

| | Before | After |
|---|---|---|
| Description of the server | a wiki page from 2021 ([`RUNBOOK.md`](before/RUNBOOK.md)) and the shell history ([`hotfixes.sh`](before/hotfixes.sh)) | [`after/`](after/): 13 resources in 4 files, the reason for every setting next to it |
| Containers, network, volume | `docker run`, `docker update` | Docker provider 4.7.0 |
| Roles, grants, extension in PostgreSQL | typed into `psql`, stored only in the data volume | PostgreSQL provider 1.27.0, resources in [`database.tf`](after/database.tf) |
| Passwords | in the command line and in the environment of the containers | three files mounted into the containers; write-only attributes, nothing in the state |
| A change typed on the server | stays, unknown to everyone else | shows in the next `terraform plan` (with one gap, see below) |
| A second environment | nobody dares | `-var name=staging`, 13 of 13 |
| The data volume | protected by habit | `prevent_destroy`: a plan that deletes it does not apply |
| Terraform | | 1.17.3 |

## Layout

```
app/                   the order service (Node.js 24, PostgreSQL driver); identical in every environment
before/
  RUNBOOK.md           the wiki page
  runbook.sh           its commands, in its order
  hotfixes.sh          what was typed on the server afterwards, incident by incident
first-port/            the wiki page as Terraform: main.tf, init.sql, nginx.conf
after/
  versions.tf          providers; how Terraform reaches PostgreSQL
  main.tf              network, volume, three containers
  database.tf          roles, database, extension, grants, default privileges
  nginx.conf.tftpl     the proxy configuration
  adoption/import.tf   used once: takes the existing server over
tests/
  contract.py          13 checks of what the environment does; knows nothing about how it was made
  ownership.py         8 tests of what happens after the first apply
  adoption.py          5 tests after the old server was taken over
  outage.py            measures how long the site does not answer
  expect.py            runs a test file and checks that exactly the expected tests fail
scripts/               build, by-hand, tf, adopt, staging, clean
```

## Run it

Docker, Python 3.10 or newer and Terraform 1.11 or newer on a Linux host. The tests end one process with
`kill -9`, so they need root or `sudo` without a password. Everything is created under the names `shop-*`
and `staging-*`; `scripts/clean.sh` removes it, data included.

```
scripts/build-app.sh

scripts/by-hand.sh                                   # the server as it is today
(cd tests && python3 expect.py contract)             # 13 of 13

scripts/orders.sh                                    # three orders, so that there is something to lose
scripts/adopt.sh                                     # Terraform takes the server over
(cd tests && python3 expect.py adoption && python3 expect.py contract && TARGET=after python3 expect.py ownership)

scripts/staging.sh apply -auto-approve               # a second environment on ports 8081 and 5433
(cd tests && SHOP_NAME=staging SHOP_PORT=8081 SHOP_DB_PORT=5433 python3 expect.py contract)

scripts/clean.sh
scripts/tf.sh first-port apply -auto-approve         # the first port on an empty machine
(cd tests && python3 expect.py contract 03 04 06 08 09 10 11 12 13)
```

## The contract

[`tests/contract.py`](tests/contract.py) sends HTTP requests through the proxy, runs SQL over the network as
the logins people use, and asks Docker about the containers. Four checks describe what the wiki page
describes. Nine describe a fix that was made later.

| # | Check | Where it comes from |
|---|---|---|
| 01 | The list of orders is served through the proxy | wiki |
| 02 | A new order is saved | wiki |
| 03 | Search finds a customer despite a typing mistake | 2023-06, `CREATE EXTENSION pg_trgm` by the DBA |
| 04 | A scanned delivery note of 5 MB is accepted | 2022-03, `client_max_body_size` edited on the server |
| 05 | The application sees the address of the client | wiki |
| 06 | The reporting login reads the orders | wiki |
| 07 | The reporting login cannot change an order | 2024-02, audit |
| 08 | A report is stopped after 30 seconds | 2024-11, a report held a lock for forty minutes |
| 09 | The database port is closed to other machines | 2024-02, audit |
| 10 | The application comes back after a crash | 2022-09, `docker update --restart` |
| 11 | The application cannot take more than 256 MB | 2025-05, the kernel killed PostgreSQL |
| 12 | The application log cannot fill the disk | 2023-01, disk full |
| 13 | The day of a report is the day in Berlin | 2025-10, `ALTER DATABASE ... SET timezone` |

## Results

All numbers are from one build of this repository on GitHub Actions, run 50024607300 (`ubuntu-latest`,
Docker 29.4.2, Terraform 1.17.3, PostgreSQL 17, nginx 1.29). The pass and fail lists are enforced by every
build; the seconds differ a little from run to run.

| Environment | Contract | Fails |
|---|---|---|
| The server built by hand (wiki page, then the fixes) | 13 of 13 | |
| The wiki page alone, typed by hand on an empty machine | 4 of 13 | 03 04 07 08 09 10 11 12 13 |
| First port, empty machine | 4 of 13 | 03 04 06 08 09 10 11 12 13 |
| First port, on the old server's volume | 8 of 13 | 04 09 10 11 12 |
| Finished configuration, empty machine | 13 of 13 | |
| Finished configuration, second environment `staging` | 13 of 13 | |
| The server built by hand after `scripts/adopt.sh` | 13 of 13 | |

| | Ownership tests |
|---|---|
| First port | 3 of 8 (fails 02 04 05 06 07) |
| Finished configuration, empty machine | 8 of 8 |
| Finished configuration, after taking the old server over | 8 of 8 |

Taking the server over: the plan read `9 to import, 7 to add, 2 to change, 3 to destroy`. The three destroyed
objects are the hand-made containers; the network, the volume and everything inside PostgreSQL were imported.
While it was applied, the list of orders was requested ten times a second: 78 of 444 requests failed and the
site did not answer for 7.8 seconds. The three orders entered before were there afterwards, the volume was the
same volume, and the next plan had nothing to do (adoption tests 5 of 5).

The finished configuration built an environment on an empty machine in 18 seconds, image downloads included,
and the second environment next to it in 10 seconds.

## What the first port gets wrong

Nothing in `terraform apply` says so. The plan is clean and a second plan has nothing to do.

**It describes the wiki page, and the server stopped matching the wiki page in 2022.** Eight of its nine
failures come from the eight fixes, one from each. Two of them answer with an error when somebody runs into them: search answers
500 because the extension is missing, a 5 MB upload gets 413. The others say nothing until the day they
matter: the reporting login has no time limit, the database listens on every address of the host, the
application stays down after a crash, it has no memory limit, its log has no size limit, and reports cut the
day in UTC.

**It is not even the wiki page.** The wiki grants reporting its rights in step 5, after the application has
started and created its tables. The first port puts the SQL into
[`init.sql`](first-port/init.sql), which the PostgreSQL image runs when it initialises an empty data
directory. At that moment there are no tables, so `GRANT ALL ON ALL TABLES` grants nothing. Check 06 fails:
reporting cannot read. Check 07, "reporting cannot change an order", passes for the same reason. The wiki
page typed by hand has it the other way round: 06 passes and 07 fails.

**On the old server it behaves differently.** `terraform apply` first stops with `network with name shop
already exists`. After the containers and the network are removed, it applies. The volume `shop-pgdata` is now
in the state as a resource Terraform created; Docker returns an existing volume when asked to create one of
the same name, so there was no error and no import. Because the data directory is not empty, the image does
not run `init.sql` at all. Everything the DBA typed over four years is still in the volume, and four more
checks pass (03, 06, 08, 13) than on an empty machine. The fixes that lived in `docker run` flags and in the
nginx file are gone: the upload limit, the closed port, the restart policy, the memory limit, the log limit.
The server lost five of its fixes in an apply that reported success.

**It does not own what it created** ([`tests/ownership.py`](tests/ownership.py)):

| # | Test | First port | Finished |
|---|---|---|---|
| 01 | A second plan has nothing to do | passes | passes |
| 02 | The state file holds no password | all three are in it | passes |
| 03 | A container setting changed by hand shows in the next plan | passes | passes |
| 04 | A grant typed into psql shows in the next plan | "No changes" | passes |
| 05 | A dropped extension is put back by the next apply | it never had one | passes |
| 06 | The site answers after the application got another address | 502 | passes |
| 07 | No plan can delete the volume with the orders | `plan -destroy` lists it | passes |
| 08 | Known gap: a file edited inside a container is not seen | not seen | not seen |

## What the finished configuration does

**The database is described, not initialised.** Roles, the database, the extension, the grant and the default
privileges are resources ([`database.tf`](after/database.tf)). Terraform connects to PostgreSQL on the loopback
address, compares, and changes what differs, on an empty data directory and on a four-year-old one alike. The
default privileges are what makes the order of steps irrelevant: tables the application creates later are
readable by reporting without anyone granting anything.

**The passwords are not in the state.** The containers get them as mounted files
(`POSTGRES_PASSWORD_FILE`, `DB_PASSWORD_FILE`), the roles through the write-only attribute `password_wo`, and
the provider reads its own from a file when it plans. Copying three passwords into `after/secrets/` is the one
manual step that is left.

**The 502 of 2023 is fixed where it comes from.** nginx looks up the name of the application container once,
at start. The finished [`nginx.conf.tftpl`](after/nginx.conf.tftpl) uses Docker's DNS server and a variable in
`proxy_pass`, so a replaced container is found without restarting the proxy. Ownership test 06 removes the
application container, lets another container take its address, and applies.

**The existing server is imported.** [`adoption/import.tf`](after/adoption/import.tf) has nine `import`
blocks. The network, the volume, both roles, the database and the extension are kept as they are. The three
containers are imported too, so that Terraform itself removes them and starts its own: no `docker rm` typed
by a person, and the database container is replaced only after the plan has read the roles out of the old one.

**One thing had to be changed on the server before the import.** The DBA typed
`ALTER ROLE shop_report SET statement_timeout = '30s'`. PostgreSQL stores the value as typed, the provider
reads it as a number of milliseconds, and the plan stops:
`error reading statement_timeout: strconv.Atoi: parsing "30s": invalid syntax`.
[`scripts/adopt.sh`](scripts/adopt.sh) sets the same value as `30000` first. The build runs the import without
this step and checks that it stops there.

## What Terraform still does not see

- A file edited inside a running container. The provider uploads `default.conf` when it creates the proxy
  and does not read it back. Ownership test 08 edits the file, reloads nginx and asserts that the plan says
  "no changes"; the test exists so that this README cannot claim more.
- The time zone the DBA set on the database in 2025. The finished configuration sets it on the server
  instead; on the adopted server the old setting is still inside the volume (adoption test 05). It is
  harmless and it is exactly the kind of thing this case is about.
- Anything nobody put into a resource. Terraform compares what it was told to manage. A role created by hand
  next to the two it knows is invisible to it.

## What was not verified

- No cloud provider. The provider here is Docker on one host. Importing a VPC, a managed database or IAM
  follows the same steps (`import` blocks, a plan that must not destroy what holds data), but none of it was
  run.
- Remote state and locking. The state is a local file; two people applying at once were not tested.
- A pipeline that runs `plan` on every change and `apply` after review, and a scheduled plan that reports
  drift. The tests call `terraform plan` themselves.
- A secrets manager. The passwords are files on the host.
- OpenTofu. Only Terraform 1.17.3 was run.
- Taking the server over without an outage. 7.8 seconds were measured with an empty database of three
  orders; PostgreSQL with real data takes longer to stop and start.
- The dependency lock file. `.terraform.lock.hcl` is not committed here; a real project commits it.
- Terraform runs against the Docker socket, which is root on the host. Who may run `apply` was not part of
  the case.

## Write-up

- English: https://legacymodernizationhub.com/cases/infrastructure-as-code-for-an-existing-server/
- German: https://legacy-modernisierung.de/fallbeispiele/infrastructure-as-code-fuer-einen-bestehenden-server/
