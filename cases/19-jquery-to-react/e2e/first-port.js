// The first React port is kept in the repository to show what it misses. This script runs the same tests
// against it, twice: as it was written, and built on the request layer of the finished version. It fails
// if the result is not the documented one, then prints what a user of the first port would see.
//   node first-port.js
const { execFileSync, spawn } = require('node:child_process');
const { chromium, request: http } = require('@playwright/test');

const EXPECTED = {
  'first-port': ['shows every order with its total and the express mark'],
  'first-port-with-request-layer': ['shows every order with its total and the express mark', 'Delete asks first, removes the order and says so; Cancel sends nothing'],
};

function runTests() {
  let output;
  try {
    output = execFileSync('npx', ['playwright', 'test', '--reporter=json'], { env: { ...process.env, APP: Object.keys(EXPECTED).join(',') }, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  } catch (error) {
    output = error.stdout;   // failing tests are the point; the report is still on stdout
  }
  const passed = Object.fromEntries(Object.keys(EXPECTED).map((name) => [name, []]));
  let total = 0;
  const walk = (suite) => {
    for (const spec of suite.specs ?? []) for (const run of spec.tests) {
      if (run.projectName === 'first-port') total++;
      if (run.results.at(-1).status === 'passed') passed[run.projectName].push(spec.title);
    }
    (suite.suites ?? []).forEach(walk);
  };
  JSON.parse(output).suites.forEach(walk);

  let asDocumented = true;
  for (const [name, titles] of Object.entries(passed)) {
    console.log(`${name}: ${titles.length} of ${total} tests pass`);
    titles.forEach((title) => console.log(`  passes: ${title}`));
    if (JSON.stringify([...titles].sort()) !== JSON.stringify([...EXPECTED[name]].sort())) asDocumented = false;
  }
  return asDocumented;
}

async function observe(name, root, port) {
  const server = spawn('node', ['../server/server.js', '--root', root, '--port', String(port)], { stdio: 'ignore' });
  const baseURL = `http://127.0.0.1:${port}`;
  const api = await http.newContext({ baseURL });
  for (let i = 0; i < 50; i++) { try { await api.get('/login'); break; } catch { await new Promise((r) => setTimeout(r, 100)); } }
  const browser = await chromium.launch();
  const page = await (await browser.newContext({ baseURL, locale: 'de-DE' })).newPage();
  const pageErrors = [];
  page.on('pageerror', (error) => pageErrors.push(error.message));

  const at = (name) => page.locator(`[data-test="${name}"]`);
  const customers = () => page.locator('[data-test="row"] [data-test="customer"]').allTextContents();
  const posts = async () => (await (await api.get('/api/_log')).json()).filter((entry) => entry.method === 'POST');
  const stored = async () => (await api.get('/api/orders')).json();
  const fresh = async () => { await api.post('/api/_reset'); await page.goto('/'); await page.waitForSelector('[data-test="row"]'); pageErrors.length = 0; };
  const fill = async (customer, qty, price) => { await at('customer-name').fill(customer); await at('sku').fill('A-100'); await at('qty').fill(qty); await at('price').fill(price); };
  const say = (what, value) => console.log(`  ${what}: ${JSON.stringify(value)}`);

  console.log(`\n${name}, what a user sees`);
  await fresh();
  say('totals in the list', await at('order-total').allTextContents());
  say('note of order 1', await at('order-note').first().innerText());

  await fill('Clara', '2,5', '10,00');
  await at('express').check();
  say('amount of the line 2,5 x 10,00', await at('line-total').textContent());
  await at('save').click();
  await page.waitForTimeout(800);
  say('after Save, the message', await at('message').textContent());
  say('after Save, fields the server found in the request', (await posts())[0].fields);
  say('after Save, stored as', (await stored()).slice(3).map(({ customer, express, total }) => ({ customer, express, total })));

  await fresh();
  await at('save').click();
  await page.waitForTimeout(800);
  say('Save on an empty form, the message', await at('message').textContent());
  say('Save on an empty form, text next to Customer', await at('error-customer').textContent());

  await fresh();
  await fill('Dora', '1', '10');
  await at('save').dblclick();
  await page.waitForTimeout(1000);
  say('double click on Save, requests sent', (await posts()).length);
  say('double click on Save, orders stored', (await stored()).length - 3);

  await fresh();
  await fill('Dora', '1', '10');
  await at('customer-name').press('Enter');
  await page.waitForTimeout(800);
  say('Enter in the customer field, requests sent', (await posts()).length);

  await fresh();
  page.once('dialog', (dialog) => dialog.accept());
  await at('delete').nth(1).click();
  await page.waitForTimeout(800);
  say('Delete order 2, the message', await at('message').textContent());
  say('Delete order 2, orders on the server afterwards', (await stored()).map((order) => order.id));

  await fresh();
  await at('search').pressSequentially('Anj');
  await page.waitForTimeout(100);
  say('search "Anj", list after 0.1 s', await customers());
  await page.waitForTimeout(800);
  say('search "Anj", list after 0.9 s', await customers());

  await fresh();
  await api.post('/api/_expire');
  await at('search').fill('Anna');
  await page.waitForTimeout(800);
  say('session expired, list after searching "Anna"', await customers());
  say('session expired, notice on the page', (await at('session-expired').count()) > 0);
  say('session expired, error in the browser console', pageErrors);

  await browser.close();
  server.kill();
}

(async () => {
  const asDocumented = runTests();
  await observe('first-port', '../first-port/dist', 4322);
  await observe('first-port-with-request-layer', '../first-port/dist-with-request-layer', 4323);
  if (!asDocumented) { console.error('\nThe first port no longer fails the way the README says.'); process.exit(1); }
})();
