# Case 33: Struts 1 and JSP to Spring Boot

An expense desk as a Struts 1.3 application with JSP pages on Tomcat 9 and Java 8 (actions, a session-scoped
`ActionForm`, `validation.xml`, the Struts tag libraries, security in `web.xml` and in `struts-config.xml`), and the
same application on Spring Boot 4.2 and Java 21 with Spring MVC, the same JSP pages and the same addresses.

A contract of 26 checks drives a running application the way a browser does: it follows links by their text, fills
in fields by their name, presses buttons by their label and sends every hidden field the page put into the form. It
does not know which version it talks to. The old version passes all of it. A port that replaces every Struts class
and tag with its Spring counterpart compiles, starts, lets a user click through the wizard, and passes 14. None of
the twelve failures is a compile error or an error at startup.

| | Before | After |
|---|---|---|
| Java | 8 | 21 |
| Platform | Struts 1.3.10 on Tomcat 9.0.125 (Servlet 4, `javax`) | Spring Boot 4.2.1, Spring MVC, embedded Tomcat 11 (`jakarta`) |
| Requests | `Action`, `DispatchAction`, `struts-config.xml` | `@Controller` methods on the same `.do` addresses |
| Form | `ValidatorForm` with `scope="session"`, `reset()` | a plain class with `@SessionAttributes`, ended with `SessionStatus` |
| Rules for the fields | `validation.xml` (`required`, `mask`, `date`) | `ClaimRules`, the same rules and the habits of the Struts validator as code |
| Pages | JSP with `html:`, `bean:` and `logic:` tags | JSP with JSTL and the Spring form tags, every value through `c:out` |
| Double submit | `saveToken()` / `isTokenValid()` | `FormToken`, one token per wizard; the CSRF token is something else |
| Security | `web.xml` (BASIC, role `employee`), `roles="approver"` in `struts-config.xml`, users in `conf/tomcat-users.xml` | Spring Security 7, both rules in one place, the same user file |
| What is deployed | a WAR of 4,152,015 bytes into a Tomcat of 21 MB | one executable WAR of 38,239,383 bytes |
| Contract | 26 / 26 | 26 / 26 |

## Layout

```
db/schema.sql     the table and the six claims the old application left behind (H2, in memory)
users/            conf/tomcat-users.xml of the old server
contract/         the contract (26 checks) and two checks for what was changed on purpose; runs on Java 21
before/           the Struts application; before/server/ builds the Tomcat it runs on
first-port/       every Struts class and tag replaced with its Spring counterpart, and nothing else
after/            the application that passes the contract on Spring Boot
run.sh            builds and starts one version, runs the checks against it
```

## What the first port got wrong

`first-port/` is `before/` translated with the usual table: an `Action` becomes a controller method, a
`DispatchAction` becomes one mapping per value of the parameter, a form bean with `scope="session"` becomes
`@SessionAttributes`, a rule in `validation.xml` becomes a Bean Validation annotation with the old message,
`<bean:write name="claim" property="purpose"/>` becomes `${claim.purpose}`, `<html:form>` becomes `<form:form>`,
`saveMessages(session, ...)` becomes `session.setAttribute(...)`, and `web.xml` becomes a `SecurityFilterChain`.
It compiles and starts in 4.3 seconds. After the whole contract has run, its log holds two errors and one warning;
they name the requests of checks 21 and 24.

| Check | What the user sees | What Struts did that nobody wrote down |
|---|---|---|
| 23 | an employee sends the approval request by hand: the claim is approved | `roles="approver"` is one attribute of the action in `struts-config.xml`. `web.xml` was translated; this attribute was not. The button was hidden in both versions. |
| 19 | "Speichern" pressed twice: two claims | `saveToken()` and `isTokenValid()` have no counterpart in the table. The CSRF token of Spring Security looks like one. It belongs to the session and is valid for every click. |
| 17 | after a claim is saved, "Neue Abrechnung" opens with the purpose, date and amount of the claim just saved | `session.removeAttribute("claimForm")` was translated as it stood. Spring puts every `@SessionAttributes` object back into the session when the method returns. |
| 16 | "Abbrechen" does not throw the unfinished claim away | The same. |
| 18 | "Abrechnung RK-0012 wurde gespeichert." stays on the list on every later visit | Struts removes a message from the session once a page has shown it. A session attribute stays. |
| 06 | a purpose typed as `<b>Messe</b> <script>...` becomes elements of the page | `bean:write` escapes unless told not to. `${...}` in a JSP does not. |
| 09 | 31.02.2026 is accepted as a travel date | The `date` rule with `datePatternStrict` rejected it. The annotation checks the shape, and `LocalDate.parse` with the pattern `dd.MM.yyyy` reads the text as 28 February. |
| 10 | a claim without a project: "Projekt ist ungültig." | The Struts validator applies `mask` only to a field that is not empty. `@Pattern` applies it to the empty string. |
| 07 | an empty form: five messages instead of three | The Struts validator stops at the first rule a field breaks. Bean Validation reports every rule. |
| 13 | kilometres left empty: the step is shown again with "Failed to convert property value of type 'java.lang.String' to required type 'int' for property 'km'" | Struts fills an `int` property from an empty field with 0. Spring reports a type mismatch. |
| 21 | a scanned receipt of 3 MB: 413 | Struts accepts uploads up to 250 MB if nothing is configured. Spring Boot accepts 1 MB if nothing is configured. |
| 24 | `/claim.do?id=5`, the address in years of reminder mails: 400 | The `DispatchAction` had a method `unspecified()` for a request without `method`. No line of the application calls it by name. |

Twelve of 26 checks fail. In two the application does what it must not do and answers as if all were well (23, 19).
In three it keeps what should be gone (16, 17, 18). One is a script injection (06). One accepts a date that does not
exist (09). Four refuse input that was fine for years (10, 13, 21, 24), and one shows more messages than before (07).

Checks 16 and 17 are one finding.

## What `after/` does about it

- `SecurityConfig` holds both rules: everything for `employee`, `/approve.do` for `approver`.
- The wizard ends with `SessionStatus.setComplete()` after "Speichern" and after "Abbrechen".
- `FormToken` issues a token when the wizard opens and accepts it once. The second click is answered with
  "Diese Abrechnung wurde bereits gespeichert.", as before.
- The confirmation is a flash attribute: shown on the next page, then gone.
- Every value in the pages goes through `<c:out>`. The form tags of Spring escape on their own.
- `ClaimRules` replaces the annotations: a field of blanks is empty, a rule other than "required" skips an empty
  field, a field gets one message, and a date is parsed with `uuuu` and `ResolverStyle.STRICT`.
- `km` is text in the form and becomes a number in `ClaimRules`; empty is 0.
- `spring.servlet.multipart.max-file-size=20MB`. The old limit of 250 MB was nobody's decision.
- `/claim.do` without `method` shows the claim.
- The users keep their names, passwords and roles: `TomcatUsers` reads `conf/tomcat-users.xml` of the old server.
  Both Spring Boot versions use it.
- Only the seven fields the pages show are bound from a request (`setAllowedFields`).

`first-port/` and `after/` differ in 10 of 20 files and 157 changed lines.

## Two differences decided on purpose

`DifferenceTest` holds two things the old application does and the new one does not. The old version passes both;
the workflow expects the new version to fail exactly these two.

| | Before | After |
|---|---|---|
| kilometres typed as `ca. 120` | stored as 0, no message | "Kilometer ist keine Zahl." |
| a step of the wizard sent after the session is gone | a new, empty form is checked and the step shown with its messages | 403: the CSRF token went with the session, the user opens the wizard again |

The second one is a cost of the new platform, not a gain, and is listed here so that somebody decides whether a
friendlier answer is worth writing.

## Run it

You need JDK 8, JDK 21, Maven, `curl` and `unzip`.

```bash
export JAVA8_HOME=/path/to/jdk8 JAVA21_HOME=/path/to/jdk21
./run.sh before                  # the first run downloads Tomcat 9.0.125 from Maven Central (14 MB) and configures it
./run.sh first-port              # fails 12 of 26
./run.sh after
./run.sh after difference        # fails 2 of 2, on purpose
```

Every run starts the application with the six claims of `db/schema.sql`. `before/server/setup.sh` does what an
administrator once did by hand: it copies `tomcat-users.xml` into the server and sets the port.

## What is verified, and what is not

All numbers are from GitHub Actions run 52350813883 (ubuntu-26.04, Temurin 8u514 and 21.0.13).

| Check | Result |
|---|---|
| Contract, Struts application on Tomcat 9.0.125, JDK 8 | 26 / 26 |
| Contract, first port, Spring Boot 4.2.1, JDK 21 | 14 / 26 |
| Contract, finished version, Spring Boot 4.2.1, JDK 21 | 26 / 26 |
| Differences decided on purpose, Struts application | 2 / 2 |
| Differences decided on purpose, finished version | 0 / 2, as intended |

The workflow is green only if the first port fails exactly the twelve checks named above and the finished version
fails exactly the two differences. The log of the finished version holds no warning and no error after the
contract. Tomcat started the old application in 0.9 seconds; the new one started in 4.6 seconds on the same kind of
runner.

Not verified:

- **A browser.** The contract is an HTTP client that behaves like one: cookies, redirects, hidden fields,
  multipart uploads. It runs no JavaScript, and the application has none. The script of check 06 is found in the
  page, not executed.
- **A real code base.** 14 Java files and six pages. No Tiles, no Struts modules, no `LookupDispatchAction`, no
  indexed or nested form properties, no custom `RequestProcessor`, no `html:select` with collections, no Struts 2.
  Each has its own replacement and its own list of things the framework did.
- **The database.** H2 in memory, one table, the same JDBC class in all three versions. The case is about the web
  layer; nothing here says anything about Hibernate 3 mappings or a connection pool of the old server.
- **Other containers.** Tomcat 9 only. The application was not run on WebSphere, WebLogic or JBoss, where the
  login and the users are configured differently.
- **The refusal in check 23.** Struts 1.3 answers the forged approval with 500 (an `UnauthorizedActionException`
  nobody handles), the new version with 403. The contract accepts both and checks that the claim is still open.
- **More than one instance.** The form, with the bytes of the receipt, lives in the session of one process in every
  version. Two instances need sticky sessions or a session store; see case 14.
- **Uploads above the new limit.** A file over 20 MB was not sent, and the 413 it would get is not a page.
- **Form login and single sign-on.** BASIC authentication against three users in a file stands in for both.
- **JSP as a choice.** The pages stayed JSPs so that the port can be compared line by line. Whether to move to
  another template engine is a second project, and an executable WAR with JSPs has limits of its own.
- **Load, memory and cost.** No load test. The known vulnerabilities of Struts 1, which has had no release since
  2008 and no support since 2013, are the usual reason for this migration and were not demonstrated.
