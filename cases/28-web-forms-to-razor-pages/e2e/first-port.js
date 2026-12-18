// The first Razor Pages port is kept in the repository to show what it misses. This script runs the same tests
// against it, fails if the result is not the documented one, then prints what a user of the first port would see.
//   FIRST_PORT_URL=http://localhost:5082 node first-port.js
const { execFileSync } = require('node:child_process');
const { chromium, request: http } = require('@playwright/test');
const { action, row, openList, search, openSupplier, save } = require('./tests/helpers');
const { suppliers } = require('./tests/seed');

const baseURL = process.env.FIRST_PORT_URL || 'http://localhost:5082';
const EXPECTED_TO_FAIL = ['E04', 'E05', 'E07', 'E08', 'E09', 'L06', 'L09', 'U01'];

function runTests() {
  let output;
  try {
    output = execFileSync('npx', ['playwright', 'test', '--reporter=json', '--trace', 'off'],
      { env: { ...process.env, APP_URL: baseURL, PW_JSON: '' }, encoding: 'utf8', maxBuffer: 64 * 1024 * 1024 });
  } catch (error) {
    output = error.stdout; // failing tests are the point; the report is still on stdout
  }
  const passed = [];
  const failed = [];
  const walk = (suite) => {
    for (const spec of suite.specs ?? []) {
      (spec.tests.every((run) => run.results.at(-1).status === 'passed') ? passed : failed).push(spec.title);
    }
    (suite.suites ?? []).forEach(walk);
  };
  JSON.parse(output).suites.forEach(walk);
  console.log(`first port: ${passed.length} of ${passed.length + failed.length} tests pass, ${failed.length} fail`);
  failed.sort().forEach((title) => console.log(`  fails: ${title}`));
  return JSON.stringify(failed.map((title) => title.slice(0, 3)).sort()) === JSON.stringify(EXPECTED_TO_FAIL);
}

async function observe() {
  const api = await http.newContext({ baseURL });
  const browser = await chromium.launch();
  const context = await browser.newContext({ baseURL, locale: 'de-DE' });
  const page = await context.newPage();
  const say = (what, value) => console.log(`  ${what}: ${JSON.stringify(value)}`);
  const fresh = () => api.post('/test-hooks/reset');
  const cells = async (number) => (await row(page, number).getByRole('cell').allTextContents()).map((text) => text.trim()).filter(Boolean);
  const texts = async (selector) => (await page.locator(selector).allTextContents()).map((text) => text.trim().replace(/\s+/g, ' '));
  const active = suppliers[1];
  const blocked = suppliers[5];
  const noBankDetails = suppliers[4];

  console.log('\nfirst port, what a user sees');

  await fresh();
  await openSupplier(page, active);
  await page.getByLabel('Bestelllimit').fill('750.50');
  await save(page);
  await page.waitForLoadState();
  say('E04 limit typed as 750.50, message', await texts('.message, .errors li'));
  await openList(page); await search(page, active.number);
  say('E04 limit typed as 750.50, the list then shows', await cells(active.number));

  await fresh();
  await openSupplier(page, active);
  await page.getByLabel('Telefon').fill('040 123456');
  const [response] = await Promise.all([page.waitForResponse((r) => r.request().method() === 'POST'), page.getByLabel('Telefon').press('Enter')]);
  await page.waitForLoadState();
  say('E05 Enter in "Telefon", request sent to', new URL(response.url()).pathname + new URL(response.url()).search);
  say('E05 Enter in "Telefon", message', await texts('.message, .errors li'));
  say('E05 Enter in "Telefon", phone number in the form afterwards', await page.getByLabel('Telefon').inputValue());
  await openList(page); await search(page, active.number);
  say('E05 Enter in "Telefon", the list then shows', await cells(active.number));

  await fresh();
  await openSupplier(page, blocked);
  await page.getByLabel('Telefon').fill('089 4711');
  await save(page);
  await page.waitForLoadState();
  say('E07 saving a blocked supplier, message', await texts('.message, .errors li'));
  await openSupplier(page, blocked);
  say('E07 saving a blocked supplier, phone number stored', await page.getByLabel('Telefon').inputValue());

  await fresh();
  await openSupplier(page, noBankDetails);
  await page.getByLabel('Einstufung').evaluate((select) => { select.add(new Option('A – bevorzugt', 'A')); select.value = 'A'; });
  await save(page);
  await page.waitForLoadState();
  say('E08 rating A sent for a supplier without bank details, message', await texts('.message, .errors li'));
  await search(page, noBankDetails.number);
  say('E08 rating A sent for a supplier without bank details, the list then shows', await cells(noBankDetails.number));

  await fresh();
  await openList(page);
  await action(page, 'Neuer Lieferant').click();
  await page.getByLabel('Ort').fill('Kiel');
  await page.getByLabel('Warengruppe').selectOption('Verpackung');
  await page.getByLabel('Untergruppe').locator('option', { hasText: 'Kartonagen' }).waitFor({ state: 'attached' });
  say('E09 product group chosen on an empty form, messages', await texts('.errors li'));

  await fresh();
  await openList(page);
  await search(page, 'gmbh');
  await action(page, 'Name').click();
  await action(page, '2').click();
  await page.waitForLoadState();
  const before = { address: new URL(page.url()).search, count: await texts('p:has-text("Lieferanten")'), firstRow: (await texts('tr:has(td) td:first-child'))[0] };
  await action(page.getByRole('row').filter({ hasText: /L-\d{5}/ }).filter({ hasText: 'aktiv' }).first(), 'Sperren').click();
  await page.waitForLoadState();
  say('L06 before "Sperren" on page 2 of a filtered, sorted list', before);
  say('L06 after it', { address: new URL(page.url()).search, message: await texts('.message'), count: await texts('p:has-text("Lieferanten")'), firstRow: (await texts('tr:has(td) td:first-child'))[0], searchBox: await page.getByLabel('Suche').inputValue() });

  await fresh();
  await openList(page);
  const [download] = await Promise.all([page.waitForEvent('download'), action(page, 'CSV-Export').click()]);
  const chunks = [];
  for await (const chunk of await download.createReadStream()) chunks.push(chunk);
  const file = Buffer.concat(chunks);
  let crlf = 0; let lfOnly = 0;
  file.forEach((byte, i) => { if (byte === 0x0a) { if (file[i - 1] === 0x0d) crlf++; else lfOnly++; } });
  say('L09 export of all 37 suppliers', { bytes: file.length, linesEndingCRLF: crlf, linesEndingLF: lfOnly, firstDataLine: file.toString('latin1').split('\n')[1].replace('\x80', '€') });

  for (const address of ['/Default.aspx', '/Suppliers.aspx', '/SupplierEdit.aspx?id=7']) {
    say(`U01 ${address}, status`, (await api.get(address, { maxRedirects: 0 })).status());
  }
  await browser.close();
}

(async () => {
  const asDocumented = runTests();
  await observe();
  if (!asDocumented) {
    console.error(`\nThe first port does not fail the way the README says (expected to fail: ${EXPECTED_TO_FAIL.join(', ')}).`);
    process.exit(1);
  }
})();
