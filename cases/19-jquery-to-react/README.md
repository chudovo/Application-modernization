# Case 19: jQuery to React

An order entry screen written with jQuery 1.12, and the same screen written with React 19. A screen like this has
no component to port: the page is the state, and a dozen handlers read it and write it. It is rewritten, and the
question is how to know that the people who enter orders all day get what they had.

Thirteen tests drive a real browser (Chromium, through Playwright). The same test file runs against the jQuery
application, against a first React port that is kept in the repository, and against the finished version. All of
them talk to the same small backend, which is not changed.

| | Before | After |
|---|---|---|
| Library | jQuery 1.12.4 | React 19.3 |
| Language, build | JavaScript, no build step | TypeScript, Vite 8 |
| State | the page itself: inputs, table rows | component state |
| Requests | `$.getJSON`, `$.post`, `$.ajax` | `fetch` behind one function, [`request.ts`](after/src/request.ts) |
| Things every page did | `site.js`: CSRF header, "Working…", expired session | the same three, in `request.ts` and `App.tsx` |
| Backend | form-encoded bodies, CSRF token, 401 for script requests | unchanged |

## Layout

```
before/app/            the jQuery application: index.html, orders.js (the screen), site.js (loaded on every page)
first-port/            the first React port, and a second build of it on the finished request layer
after/                 the finished React application
server/server.js       serves any of them and the API they all call; data in memory, reset per test
e2e/tests/             the thirteen browser tests
e2e/first-port.js      runs the tests against the first port and prints what a user of it would see
```

## Run it

You need Node 22.

```bash
cd before && npm ci
```

```bash
cd after && npm ci && npm run build
```

```bash
cd first-port && npm ci && npm run build && npm run build:with-request-layer
```

```bash
cd e2e && npm ci && npx playwright install chromium && npx playwright test && node first-port.js
```

`npx playwright test` runs the jQuery application and the finished one. `APP=before` or `APP=after` in front of it
runs one of them. `node first-port.js` runs the two builds of the first port, fails if they do not fail the way
this page says, and prints the observations quoted below.

## What is verified, and what is not

All numbers are from the build in GitHub Actions (Chromium, Node 22).

| Check | Result |
|---|---|
| 13 browser tests against the jQuery application | 13 / 13 |
| The same 13 against the finished React application | 13 / 13 |
| The same 13 against the first React port | 1 / 13 |
| The same 13 against the first port built on the finished `request.ts` | 2 / 13 |

Not verified:

- **Other browsers.** Chromium only.
- **How it looks.** The tests read texts, attributes, where the cursor is and what reaches the server. No
  screenshots are compared.
- **A page-by-page migration.** A real jQuery application has dozens of pages, most of them rendered by the
  server, and is moved one page or one widget at a time, with jQuery and React on the same page for a long time.
  This case rewrites one screen in one go and does not show that.
- **jQuery plugins.** Date pickers, select boxes, grids, validation plugins: this screen has none. In a real
  application they are a large part of the work, because each one has to be replaced or wrapped.
- **A real backend.** The server here is 100 lines of Node that behave like the PHP, Rails or ASP.NET MVC backend
  such a page usually has: form fields, a CSRF token, a different answer to a script than to a browser.

## What the first port got wrong

The first React version is `orders.js` translated the way a developer translates a screen they can see: the same
table, the same form, the same requests, with a `request()` helper around `fetch` as most React code has it. It
compiles without a warning and looks the same. One test of thirteen passes.

What a user of it sees, as printed by `first-port.js`:

| What the user does | jQuery | First React port |
|---|---|---|
| Fills in an order and clicks Save | "Saved", the order is in the list | "Saved". Nothing is stored. |
| Clicks Save on an empty form | "Customer is required" next to the field | "Saved" |
| Deletes order 2 | the order is gone | "Order 2 deleted". The order is still there. |
| Types quantity `2,5` and price `10,00` | 25,00 € | 20,00 € |
| Looks at an order of 0.5 × 698.01 | 349,00 € | 349,01 € |
| Types `Anj` into the search box | Anja Roth | Anja Roth, and 0.4 s later Anna Schmidt and Anja Roth |
| Presses Enter in the customer field | the order is saved | nothing happens |
| Double-clicks Save | one request | two requests |
| Clicks "Add line" | the cursor is in the new line | the cursor stays on the button |
| Reads a note with two lines | two lines | one line |
| Works on after the session has run out | "Your session has expired. Sign in again" | nothing changes; an error in the console |
| Waits for a slow search | "Working…" | no sign that anything is happening |

None of these is an error message. The first three are the dangerous ones, and they have one cause.

### What `$.ajax` and `site.js` did without being asked

```js
$.post('api/orders', { customer: 'Clara', express: 1, lines: [{ sku: 'A-100', qty: 2.5, price: 10 }] })
  .done(saved).fail(showErrors);
```

Behind this line, the old application did five things that the line does not mention:

- **The body is form-encoded.** jQuery sends `customer=Clara&express=1&lines[0][sku]=A-100&...`, and the backend
  reads form fields. The first port sent JSON. The server found no fields in the request.
- **The CSRF token.** `site.js`, loaded on every page, sets it for all requests with `$.ajaxSetup`. `orders.js`
  never mentions it, so the port did not either, and the server answered 403.
- **403 is a failure.** `$.ajax` calls `.fail()` for any status outside 2xx. `fetch` resolves, and `await` goes
  on to the line that says "Saved". The same happens with the delete.
- **`X-Requested-With: XMLHttpRequest`.** jQuery adds it to every request to its own origin. This backend, like many, uses it to
  answer 401 to a script where it would redirect a browser to the sign-in page. Without the header, `fetch`
  follows the redirect, receives the sign-in page with status 200 and fails to parse it as JSON.
- **"Working…" and the session notice.** Both are global handlers in `site.js` (`ajaxStart`, `ajaxStop`,
  `ajaxError`).

In the finished version all five are in one file, [`request.ts`](after/src/request.ts). To see how much that file
is worth alone, the first port is built a second time on top of it, with nothing else changed:

| | First port | First port on the finished `request.ts` |
|---|---|---|
| Save | "Saved", nothing stored | stored, as 20,00 € and without the express mark |
| Save on an empty form | "Saved" | "Something went wrong", no text next to the field |
| Double click on Save | two requests, both refused | two orders stored |
| Delete | "deleted", still there | deleted |
| Tests passing | 1 of 13 | 2 of 13 |

The express mark is lost because the port sends `true` where the old code sent `1`. In JSON that is a boolean.
In a form-encoded body it is the text `true`, and the backend compares with `'1'`.

### What was in the screen itself

The rest is in `orders.js`, in lines that are easy to read past:

- **`parseFloat('2,5')` is 2.** The old code replaced the comma first. The port did not, and no error appears:
  the total is simply too low.
- **`Intl.NumberFormat` is not `toFixed`.** The old code formatted amounts by hand. The built-in formatter rounds
  349.005 up where `toFixed(2)` gives 349.00, because the number stored for 349.005 is slightly below it. It also
  puts a no-break space before the € sign. Whoever replaces the old function changes amounts by a cent.
- **`pending.abort()`.** One line cancelled the previous search before the next one was sent. In React this is
  the cleanup function of the effect. Without it, a slow answer overwrites a newer one.
- **`<form>` and `submit`.** The port used a `<div>` and a button with `onClick`, and Enter stopped working.
- **`.prop('disabled', true)`** during the request, **`.focus()`** after "Add line", and
  **`.replace(/\n/g, '<br>')`** for notes: one short line each.

## What translated without surprises

- markup in a note is shown as text: React escapes by default what the old code escaped by hand
- the confirmation before a delete, and no request after Cancel
- adding and removing lines, including removing the first of two
- the list after a save, and the emptied form

## A note on the test setup

The browser in the tests has a German locale, and the tests type `2,5` the way the users of this screen do. The
server delays a one-letter search by 400 ms and a save by 150 ms, so that an earlier answer arrives after a later
one in every run and a second click always falls into a running save.
