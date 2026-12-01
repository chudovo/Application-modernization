# Case 15: Java 8 and Spring Boot 2 to Java 21 and Spring Boot 3

An order service on Java 8, Spring Boot 2.7 and Hibernate 5, and the same service on Java 21, Spring Boot 3.5 and
Hibernate 6, on the database the old version left behind.

A contract of 22 checks drives a running service over HTTP. It does not know which version it talks to. The old
version passes all of it. A port that does only what the compiler asks for compiles, starts, and passes 11.

| | Before | After |
|---|---|---|
| Java | 8 | 21 |
| Spring Boot | 2.7.18 | 3.5.16 |
| Persistence | `javax.persistence`, Hibernate 5.6.15 | `jakarta.persistence`, Hibernate 6.6.53 |
| Spring Security | 5.7.11 | 6.5.11 |
| Security configuration | `WebSecurityConfigurerAdapter`, `antMatchers` | `SecurityFilterChain` bean, `requestMatchers` |
| Database | PostgreSQL, schema created by Hibernate 5 | the same database, not changed |
| Contract | 22 / 22 | 22 / 22 |

## Layout

```
db/schema.sql    the existing database: tables, the one sequence, three orders written by the old version
contract/        the contract (22 checks) and one hardening check; plain HTTP, runs on Java 21
before/          the service on Java 8 and Spring Boot 2.7
first-port/      the service after the changes the compiler demanded, and nothing else
after/           the service that passes the contract on Java 21 and Spring Boot 3.5
run.sh           restores the database, builds and starts one version, runs the contract against it
```

## What the first port got wrong

`first-port/` is `before/` with the version numbers raised, `javax.persistence` and `javax.validation` renamed to
`jakarta`, the security configuration rewritten as a `SecurityFilterChain` bean, and `DatatypeConverter` replaced.
It compiles without warnings about any of the following and starts without an error in the log.

| Contract checks that fail | Cause | Checks |
|---|---|---|
| A new order is created, and the four checks that create one on the way | Hibernate 6 asks for one sequence per entity, `orders_seq`. The database has `hibernate_sequence`. | 5 |
| Statistics count orders | a native `count(*)` returns `Long`, the code casts to `BigInteger` | 1 |
| Times of existing orders do not move | an `Instant` in a `timestamp` column is now read as UTC; the old rows hold local time | 1 |
| The accounting export keeps its format | the same shift, and Java 21 formats a German date and amount differently from Java 8 | 1 |
| Tracking an unknown number is a 404 | Spring Security 6 authorizes the forward to `/error`; anonymous callers get 401 | 1 |
| An address with a trailing slash still answers | Spring 6 no longer matches `/api/orders/1001/` | 1 |
| The confirmation code is the one on old delivery notes | `HexFormat` writes lower case, `DatatypeConverter` wrote upper case | 1 |

Eleven of 22 checks fail. None of the causes is a compile error, a startup error or a deprecation warning.

The export differs on Java 21 even without any change to the code. The old jar, started on the Java 21 runtime,
fails 2 of 22: both through the export, which now reads `05.03.2024, 10:30:00` with a comma and puts a
non-breaking space before the euro sign where Java 8 put a plain one.

Run with the time fix left out, the service showed which rows are affected: orders created by the new version
read back correctly, orders written by the old version moved by one hour in winter and two in summer.

## What the old version got wrong

The security rule for cancelling names `/api/orders/*/cancel`. Spring MVC 5 also routed `/api/orders/1003/cancel/`
to the same method, and the rule did not match that address. A clerk, who may not cancel, could cancel by adding a
slash. `HardeningTest` checks this. It is not part of the contract, because the old version fails it.

Spring 6 dropped the trailing slash matching, which closes the hole and breaks the clients that send the slash.
`after/` removes the slash in a filter. The filter has to run before the security rules: placed after them, the
contract still passes and the hole is back, which is the reason the hardening check exists.

## Run it

You need JDK 8, JDK 21, Maven, `psql` and a PostgreSQL server. With Docker:

```bash
docker run -d -p 54329:5432 -e POSTGRES_USER=orderdesk -e POSTGRES_PASSWORD=orderdesk -e POSTGRES_DB=orderdesk postgres:17
export JAVA8_HOME=/path/to/jdk8 JAVA21_HOME=/path/to/jdk21
```

```bash
./run.sh before
./run.sh first-port              # fails 11 of 22
./run.sh after "contract | hardening"
```

Every run drops and restores the three tables first. The service runs with `-Duser.timezone=Europe/Berlin`, as
the old server does.

## What is verified, and what is not

| Check | Where | Result |
|---|---|---|
| Contract, old version (JDK 8, Spring Boot 2.7.18) | GitHub Actions, Temurin 8u514, PostgreSQL 17 | 22 / 22 |
| Contract, new version (JDK 21, Spring Boot 3.5.16) | GitHub Actions, Temurin 21.0.13, PostgreSQL 17 | 22 / 22 |
| Hardening check, new version | GitHub Actions | 1 / 1 |
| Hardening check, old version | GitHub Actions | 0 / 1 |
| Contract, first port | GitHub Actions | 11 / 22 |
| Contract, old jar on the Java 21 runtime | GitHub Actions | 20 / 22 |

The workflow runs `run.sh` for each row. The last three rows are expected failures and are printed for the record;
the same numbers came out of a local run on OpenJDK 8u514 and 21.0.13.

Not verified:

- **Performance.** No load was applied to either version. Virtual threads, the garbage collectors of Java 21 and
  startup time are not part of this case.
- **Other databases.** The sequence and timestamp findings were measured on PostgreSQL 17 with the driver that
  each Spring Boot version brings. MySQL, Oracle and SQL Server map both differently.
- **Other time zones and other locales.** One server time zone (Europe/Berlin) and one locale (German). A server
  that already runs in UTC does not see the shift at all.
- **Intermediate steps.** Real projects go through Spring Boot 2.7 on Java 17 first. The case compares the two
  ends, plus the old jar on the Java 21 runtime.
- **Libraries the service does not use.** No messaging, no caching, no Spring Cloud, no actuator, no custom
  starter. Each of these has its own list of changes in the migration guides.
- **Authentication against a real directory.** Two users with fixed passwords stand in for it.
