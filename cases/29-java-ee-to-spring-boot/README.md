# Case 29: Java EE to Spring Boot

A seminar desk as a Java EE 8 application on WildFly 26 (EJB, JAX-RS, JPA, JSON-B, security in `web.xml` and in the
server), and the same application as a Spring Boot 4.2 jar on Java 21, on the database the old version left behind.

A contract of 25 checks drives a running application over HTTP. It does not know which version it talks to. The old
version passes all of it. A port that replaces every annotation with its Spring counterpart compiles, starts, and
passes 14. None of the eleven failures is a compile error or an error at startup, and in six of them the answer
looks right while the data is not.

| | Before | After |
|---|---|---|
| Java | 8 | 21 |
| Platform | Java EE 8 on WildFly 26.1.3 | Spring Boot 4.2.1, embedded Tomcat 11 |
| Beans | `@Stateless`, `@Singleton`, `@Schedule` | `@Service`, `@Component`, `@Scheduled` |
| HTTP | JAX-RS (RESTEasy), JSON-B (Yasson 1.0.11) | Spring MVC 7.1, Jackson 3.1 |
| Persistence | `javax.persistence`, Hibernate 5.3.28, JTA data source of the server | `jakarta.persistence`, Hibernate 7.4.18, HikariCP |
| Transactions | the container: every bean method, including the JAX-RS resources | `@Transactional` on the services, with `rollbackFor` |
| Security | `web.xml`, `@RolesAllowed`, users and roles in the server | Spring Security 7.2, method security switched on, the same user files |
| What is deployed | a WAR of 24,948 bytes into a server of 261 MB | one jar of 57,513,543 bytes |
| Contract | 25 / 25 | 25 / 25 |

## Layout

```
db/schema.sql     the existing database: four tables, five courses, six bookings written by the old version
contract/         the contract (25 checks) and three checks with two instances; plain HTTP, runs on Java 21
before/           the Java EE application; before/server/ builds the WildFly it runs on
first-port/       every annotation replaced with its Spring counterpart, and nothing else
after/            the application that passes the contract as a Spring Boot jar
users/            application-users.properties and application-roles.properties, copied from the old server
for-the-record/   a patch that puts the timer of after/ back to the way the old one worked
run.sh            restores the database, builds and starts one version, runs the checks against it
```

## What the first port got wrong

`first-port/` is `before/` translated with the usual table: `@Stateless` becomes `@Service` with `@Transactional`,
`@Singleton` becomes `@Component`, `@Schedule` becomes `@Scheduled`, `@EJB` becomes `@Autowired`, a JAX-RS resource
becomes a `@RestController`, an `ExceptionMapper` becomes an `@ExceptionHandler`, `web.xml` becomes a
`SecurityFilterChain`, `javax` becomes `jakarta`. It compiles and starts. Its log has six warnings after the whole
contract has run: three about a deprecated annotation, one that says `spring.jpa.open-in-view is enabled by default`,
and two that name the requests of checks 10 and 16.

| Check | What a client sees | What the server did that nobody wrote down |
|---|---|---|
| 04 | a clerk cancels a course: 204 instead of 403, the course and its bookings are cancelled | The EJB container read `@RolesAllowed("manager")`. The annotation still compiles, and Spring ignores it until method security is switched on with `jsr250Enabled`. |
| 19 | a booking over budget: 409 as before, but the booking exists and holds a seat | `BudgetExceededException` is a checked exception with `@ApplicationException(rollback = true)`. The annotation has no counterpart, and Spring commits on a checked exception. |
| 21 | a note is changed: 200 with the new note in the body, and the next read shows the old one | The JAX-RS resource was a `@Stateless` bean, so the resource method was the transaction and a changed entity was written at its end. A controller has no transaction. |
| 23 | rebooking to a full course: 409 as before, but the old booking is cancelled | The same: cancel and book were two calls in one transaction of the resource. Now they are two transactions. |
| 24 | a provisional booking never expires | `@Scheduled` does nothing without `@EnableScheduling`. `@Schedule` needed no switch. |
| 25 | twenty bookings at once: 201 each, 9 different numbers | A `@Singleton` bean lets one caller in at a time. A Spring singleton is one object and no lock. The table has no unique constraint on the number, because it never needed one. |
| 08 | `"cancelledAt":null`, `"note":null` where the fields used to be absent | JSON-B leaves out what has no value. Jackson writes it. |
| 07 | `2026-03-05T09:30:00.000Z` instead of `2026-03-05T09:30:00Z[UTC]` | JSON-B and Jackson write a `java.util.Date` differently. |
| 14 | no invoice yet: 200 with an empty body instead of 204 | JAX-RS answers 204 when a resource method returns `null`. |
| 10 | the course list without `limit`: 403 instead of the list | A missing `@QueryParam` is 0. A missing `@RequestParam` is an error 400, which is forwarded to `/error`, which the security rules do not let through. |
| 16 | an invalid booking: 403 instead of 400 with the fields | The same forward to `/error`. With that fixed it is a 400 with Spring's own body, and the page that reads `parameterViolations` shows nothing. |

Eleven of 25 checks fail. One is a new error status for a request that used to work (10). Five change data that
should not have changed, and answer the way the old version answered a request that went well or was refused
(04, 19, 21, 23, 25). One leaves data that should have changed (24). The other four answer with a different
status or body (07, 08, 14, 16).

Checks 19, 21 and 23 are one finding. In Java EE the transaction starts where the first bean is entered, and in this
application, as in many, the first bean is the JAX-RS resource. Putting `@Transactional` on the services, as the
translation table says, makes every service call a transaction of its own.

## What `after/` does about it

- The two operations that spanned several service calls (`note`, `rebook`) moved into `BookingService`, where one
  `@Transactional` method covers each. The services carry `rollbackFor = BudgetExceededException.class`.
  `spring.jpa.open-in-view=false`, so that a changed entity outside a transaction is an error and not a lost update.
- `@EnableMethodSecurity(jsr250Enabled = true)` makes `@RolesAllowed` mean something again. `@EnableScheduling`.
- `BookingNumbers` no longer keeps the number in memory. One statement counts in the database:
  `UPDATE counter SET last_no = last_no + 1 ... RETURNING last_no`.
- The views carry the times as text in the old format, `spring.jackson.default-property-inclusion=non_null`, the
  invoice answers `ResponseEntity.noContent()`, `limit` has a default of 0, and an `@ExceptionHandler` writes the
  violation report in the shape RESTEasy gave it, including the path `book.arg0.email`, which is the name of a
  method and an argument of a class that no longer exists.
- The users keep their passwords. WildFly stores `HEX(MD5(user:ApplicationRealm:password))`, which cannot be turned
  back into a password. `ServerUsers` reads the two files of the old server and checks a password the same way.
  Both Spring Boot versions use it; the contract logs in with the same two users everywhere.

`first-port/` and `after/` differ in 11 of 23 files and 156 changed lines.

## Two instances

The old application ran as one server, and two things in it only worked for that reason: the number in the memory of
a singleton, and a timer that selects the provisional bookings whose hold has run out and releases each one.
`ScaleTest` starts the new version twice on one database:

| Check | Result |
|---|---|
| a booking made on one instance is read on the other | passes |
| forty bookings at once on two instances get forty numbers | passes |
| thirty holds expire once each | passes; with the timer as it was, all thirty are released twice and the course shows 30 free seats too many |

Both instances run the timer in the same second, both find the same thirty bookings, and both give the seat and the
budget back. `after/` claims each booking first (`UPDATE ... WHERE id = :id AND status = 'PROVISIONAL'`) and
releases the seat only if that statement changed a row. `for-the-record/timer-without-claim.patch` takes the claim
out again; the workflow applies it and expects exactly this check to fail.

## Run it

You need JDK 8, JDK 21, Maven, `psql`, `curl`, `unzip` and a PostgreSQL server. With Docker:

```bash
docker run -d -p 54329:5432 -e POSTGRES_USER=seminars -e POSTGRES_PASSWORD=seminars -e POSTGRES_DB=seminars postgres:17
export JAVA8_HOME=/path/to/jdk8 JAVA21_HOME=/path/to/jdk21
```

```bash
./run.sh before                  # the first run downloads WildFly 26.1.3 from Maven Central (218 MB) and configures it
./run.sh first-port              # fails 11 of 25
./run.sh after
./run.sh after scale             # two instances
```

Every run drops and restores the four tables first. The applications run with `-Duser.timezone=Europe/Berlin`, as
the old server does, and hold a provisional booking for two seconds instead of fifteen minutes.

`before/server/setup.sh` does what an administrator once did by hand: it adds the PostgreSQL driver as a module,
creates the data source with `jboss-cli`, and adds two users with `add-user.sh`. None of that is in the WAR.

## What is verified, and what is not

All numbers are from GitHub Actions run 50772320960 (ubuntu-26.04, Temurin 8u514 and 21.0.13, PostgreSQL 17).

| Check | Result |
|---|---|
| Contract, Java EE application on WildFly 26.1.3, JDK 8 | 25 / 25 |
| Contract, first port, Spring Boot 4.2.1, JDK 21 | 14 / 25 |
| Contract, finished version, Spring Boot 4.2.1, JDK 21 | 25 / 25 |
| Two instances, finished version | 3 / 3 |
| Two instances, finished version with the old timer logic | 2 / 3 |

The workflow is green only if the first port fails exactly the eleven checks named above and the patched timer
fails exactly the one. The number of different booking numbers in check 25 (9 of 20) depends on timing and is the
value of that run. Startup was 4.9 s for WildFly with the application and 5.1 s for the jar on the same kind of
runner; this case shows no gain there.

Not verified:

- **A real code base.** 20 source files, no JSF or JSP pages, no JMS and no message-driven beans, no remote EJB
  interfaces, no stateful beans, no CDI events or interceptors, no JAX-WS, no JCA adapters, no JNDI lookups in code.
  Each of these has its own replacement and its own list of things the container did.
- **Other servers.** WildFly 26 only. WebSphere, WebLogic, GlassFish and Payara bring another JPA provider
  (EclipseLink or OpenJPA), another JSON library and another user store; the date format and the violation report
  of this case are those of RESTEasy and Yasson.
- **XA transactions.** One database. An application whose transactions span a database and a message queue loses
  that guarantee in a plain Spring Boot jar and needs an outbox or a transaction manager; see case 10.
- **The step in between.** WildFly 27 and later run the same application on Jakarta EE 10 with `jakarta` packages.
  That path keeps the container and was not built here.
- **Clustering of the old server.** The old application was not run on two WildFly nodes, so the table above says
  what the new version does, not what the old one would have done.
- **Persistent timers.** The `@Schedule` of this case is not persistent. A persistent EJB timer catches up after a
  restart; `@Scheduled` does not.
- **Load, memory and cost.** No load test, no comparison of memory use.
- **Sign-in against a directory.** Two users in a properties file stand in for LDAP or single sign-on.
