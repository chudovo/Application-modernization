const { test, expect } = require('@playwright/test');
const { suppliers, amount, byName } = require('./seed');
const { reset, action, dataRows, row, numbersShown, openList, search } = require('./helpers');

test.beforeEach(async ({ request }) => { await reset(request); });

const numbers = (list) => list.map((s) => s.number);

test('L01 the start page counts the suppliers and leads to the list: ten rows, 37 in total', async ({ page }) => {
  await page.goto('/');
  await expect(page.getByText('37 Lieferanten, davon 6 gesperrt.')).toBeVisible();
  await page.getByRole('link', { name: 'Zur Lieferantenliste' }).click();
  await expect(page.getByText('37 Lieferanten', { exact: true })).toBeVisible();
  expect(await numbersShown(page)).toEqual(numbers(suppliers.slice(0, 10)));
  const first = row(page, 'L-10001');
  await expect(first).toContainText('Albrecht Werkzeugbau GmbH');
  await expect(first).toContainText('Hamburg');
  await expect(first).toContainText('1.000,00 €');
  await expect(first).toContainText('04.01.2026');
  await expect(first).toContainText('aktiv');
  await expect(first.getByRole('cell', { name: 'B', exact: true })).toBeVisible();
  await expect(row(page, 'L-10006')).toContainText('gesperrt');
});

test('L02 paging: page 2 shows the next ten, page 4 the last seven', async ({ page }) => {
  await openList(page);
  await action(page, '2').click();
  await expect(dataRows(page).first()).toContainText('L-10011');
  expect(await numbersShown(page)).toEqual(numbers(suppliers.slice(10, 20)));
  await action(page, '4').click();
  await expect(dataRows(page).first()).toContainText('L-10031');
  expect(await numbersShown(page)).toEqual(numbers(suppliers.slice(30)));
});

test('L03 sorting: a click on "Name" sorts A to Z the German way, a second click Z to A, paging keeps the order', async ({ page }) => {
  await openList(page);
  const sorted = [...suppliers].sort(byName);
  await action(page, 'Name').click();
  await expect(dataRows(page).first()).toContainText(sorted[0].number);
  expect(await numbersShown(page)).toEqual(numbers(sorted.slice(0, 10)));
  await action(page, '2').click();
  await expect(dataRows(page).first()).toContainText(sorted[10].number);
  expect(await numbersShown(page)).toEqual(numbers(sorted.slice(10, 20)));

  await action(page, 'Name').click();
  const reversed = [...sorted].reverse();
  await expect(dataRows(page).first()).toContainText(reversed[0].number);
  expect(await numbersShown(page)).toEqual(numbers(reversed.slice(0, 10)));
});

test('L04 search: typing a word and pressing Enter filters the list and keeps the word in the box', async ({ page }) => {
  await openList(page);
  await page.getByLabel('Suche').fill('kartonagen');
  await page.getByLabel('Suche').press('Enter');
  await expect(page.getByText('2 Lieferanten', { exact: true })).toBeVisible();
  expect(await numbersShown(page)).toEqual(['L-10008', 'L-10030']);
  await expect(page.getByLabel('Suche')).toHaveValue('kartonagen');
});

test('L05 the product group filter applies as soon as it is chosen, and combines with the search word', async ({ page }) => {
  await openList(page);
  await page.getByLabel('Warengruppe').selectOption('Verpackung');
  await expect(page.getByText('9 Lieferanten', { exact: true })).toBeVisible();
  expect(await numbersShown(page)).toEqual(numbers(suppliers.filter((s) => s.category === 'Verpackung')));

  await search(page, 'gmbh');
  const expected = suppliers.filter((s) => s.category === 'Verpackung' && /gmbh/i.test(s.name));
  await expect(page.getByText(`${expected.length} Lieferanten`, { exact: true })).toBeVisible();
  expect(await numbersShown(page)).toEqual(numbers(expected));
  await expect(page.getByLabel('Warengruppe')).toHaveValue('Verpackung');
});

test('L06 blocking a supplier from the list leaves the user where they were: same filter, same order, same page', async ({ page }) => {
  await openList(page);
  await search(page, 'gmbh');
  const filtered = suppliers.filter((s) => /gmbh/i.test(s.name)).sort(byName).reverse();
  expect(filtered.length).toBeGreaterThan(10);
  await action(page, 'Name').click();
  await expect(dataRows(page).first()).toContainText([...filtered].reverse()[0].number);
  await action(page, 'Name').click();
  await expect(dataRows(page).first()).toContainText(filtered[0].number);
  await action(page, '2').click();
  const pageTwo = filtered.slice(10);
  await expect(dataRows(page).first()).toContainText(pageTwo[0].number);

  const target = pageTwo.find((s) => !s.blocked);
  await action(row(page, target.number), 'Sperren').click();
  await expect(page.getByText(`Lieferant ${target.number} gesperrt.`)).toBeVisible();
  await expect(row(page, target.number)).toContainText('gesperrt');
  await expect(page.getByText(`${filtered.length} Lieferanten`, { exact: true })).toBeVisible();
  expect(await numbersShown(page)).toEqual(numbers(pageTwo));
  await expect(page.getByLabel('Suche')).toHaveValue('gmbh');
});

test('L07 "Zurücksetzen" clears the search word and the product group', async ({ page }) => {
  await openList(page);
  await page.getByLabel('Warengruppe').selectOption('Werkzeug');
  await expect(page.getByText('10 Lieferanten', { exact: true })).toBeVisible();
  await search(page, 'hamburg');
  await action(page, 'Zurücksetzen').click();
  await expect(page.getByText('37 Lieferanten', { exact: true })).toBeVisible();
  await expect(page.getByLabel('Suche')).toHaveValue('');
  await expect(page.getByLabel('Warengruppe')).toHaveValue('');
});

test('L08 a search that finds nothing says so', async ({ page }) => {
  await openList(page);
  await search(page, 'gibt es nicht');
  await expect(page.getByText('0 Lieferanten', { exact: true })).toBeVisible();
  await expect(page.getByText('Keine Lieferanten gefunden.')).toBeVisible();
  await expect(dataRows(page)).toHaveCount(0);
});

// The file goes to Excel on a German Windows desktop and to an import job. Both read bytes, not characters.
test('L09 the CSV export is the list as shown, all pages, byte for byte: Windows-1252, semicolons, CRLF', async ({ page }) => {
  await openList(page);
  await page.getByLabel('Warengruppe').selectOption('Bürobedarf');
  await expect(page.getByText('9 Lieferanten', { exact: true })).toBeVisible();
  await action(page, 'Name').click();
  const expectedRows = suppliers.filter((s) => s.category === 'Bürobedarf').sort(byName);
  await expect(dataRows(page).first()).toContainText(expectedRows[0].number);

  const [download] = await Promise.all([page.waitForEvent('download'), action(page, 'CSV-Export').click()]);
  expect(download.suggestedFilename()).toBe('lieferanten.csv');
  const chunks = [];
  for await (const chunk of await download.createReadStream()) chunks.push(chunk);
  const actual = Buffer.concat(chunks);

  const lines = ['Nummer;Name;Ort;Warengruppe;Untergruppe;Zahlungsziel;Bestelllimit;Gesperrt;Geändert'];
  for (const s of expectedRows) {
    lines.push([s.number, s.name, s.city, s.category, s.subcategory, s.paymentTerms, `${amount(s.limit)} €`,
      s.blocked ? 'Ja' : 'Nein', s.changed].join(';'));
  }
  const text = lines.join('\r\n') + '\r\n';
  // Windows-1252: one byte per character, the euro sign is 0x80.
  const expected = Buffer.from([...text].map((c) => (c === '€' ? 0x80 : c.charCodeAt(0))));
  expect(actual.toString('hex')).toBe(expected.toString('hex'));
});
