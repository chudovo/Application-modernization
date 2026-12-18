// Measurements and observations that are not pass or fail. Run against any of the versions:
//   APP_URL=http://localhost:5080 node records.js
const { chromium, request: http } = require('@playwright/test');
const { action, openList, search, openSupplier, save, row } = require('./tests/helpers');
const { suppliers } = require('./tests/seed');

const baseURL = process.env.APP_URL || 'http://localhost:5080';

(async () => {
  const api = await http.newContext({ baseURL });
  const browser = await chromium.launch();
  const page = await (await browser.newContext({ baseURL, locale: 'de-DE' })).newPage();
  const say = (what, value) => console.log(`RECORD ${what}: ${JSON.stringify(value)}`);

  // Every request for a page, with what went up and what came down.
  const documents = [];
  page.on('response', async (response) => {
    const request = response.request();
    if (request.resourceType() !== 'document' || request.frame() !== page.mainFrame()) return;
    let down = 0;
    try { down = (await response.body()).length; } catch { /* redirects have no body */ }
    documents.push({ method: request.method(), status: response.status(), up: (request.postDataBuffer() || Buffer.alloc(0)).length, down });
  });
  const last = async () => { await page.waitForLoadState('networkidle'); return documents.filter((d) => d.status < 300 || d.status >= 400).at(-1); };
  const hidden = (name) => page.locator(`input[name="${name}"]`).first().inputValue().then((value) => value.length, () => 0);

  await api.post('/test-hooks/reset');
  await openList(page);
  let doc = await last();
  say('list page, first ten of 37 suppliers', { htmlBytes: doc.down, viewStateBytes: await hidden('__VIEWSTATE'), eventValidationBytes: await hidden('__EVENTVALIDATION') });

  documents.length = 0;
  await action(page, '2').click();
  await page.getByRole('row').filter({ hasText: 'L-10011' }).waitFor();
  doc = await last();
  say('click on page 2', { method: documents[0].method, bytesSentByTheBrowser: documents[0].up, htmlBytes: doc.down, addressShowsThePage: /2/.test(new URL(page.url()).search) });

  await openSupplier(page, suppliers[1]);
  doc = await last();
  say('supplier form', { htmlBytes: doc.down, viewStateBytes: await hidden('__VIEWSTATE'), eventValidationBytes: await hidden('__EVENTVALIDATION') });

  documents.length = 0;
  await page.getByLabel('Telefon').fill('040 1');
  await save(page);
  await page.getByText('gespeichert').waitFor();
  say('saving the supplier form', { method: documents[0].method, bytesSentByTheBrowser: documents[0].up });

  // A name with something that looks like markup.
  await api.post('/test-hooks/reset');
  await openSupplier(page, suppliers[1]);
  documents.length = 0;
  await page.getByLabel('Name', { exact: true }).fill('Bergmann <b>& Söhne</b> KG');
  await save(page);
  doc = await last();
  const title = await page.title();
  await openList(page); await search(page, 'L-10002');
  const cell = row(page, 'L-10002').getByRole('cell').nth(1);
  say('name typed as "Bergmann <b>& Söhne</b> KG"', { status: doc.status, pageTitle: title, listShows: (await cell.innerText()).trim(), boldInTheList: await cell.locator('b').count() });

  // A list value the form did not offer.
  await api.post('/test-hooks/reset');
  await openSupplier(page, suppliers[4]);
  documents.length = 0;
  await page.getByLabel('Einstufung').evaluate((select) => { select.add(new Option('A – bevorzugt', 'A')); select.value = 'A'; });
  await save(page);
  doc = await last();
  say('rating A posted for a supplier it is not offered to', { status: doc.status, pageTitle: await page.title(), messages: (await page.locator('.errors li').allTextContents()) });

  await browser.close();
})().catch((error) => { console.error(error); process.exit(1); });
