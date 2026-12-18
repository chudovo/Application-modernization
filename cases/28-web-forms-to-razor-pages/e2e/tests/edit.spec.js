const { test, expect } = require('@playwright/test');
const { suppliers, subcategories } = require('./seed');
const { reset, action, row, openList, search, openSupplier, save } = require('./helpers');

test.beforeEach(async ({ request }) => { await reset(request); });

const active = suppliers[1];   // L-10002, has bank details, rating B
const blocked = suppliers[5];  // L-10006, blocked, limit 3.500,50, has bank details
const noBankDetails = suppliers[4]; // L-10005, active, rating B, no IBAN on record: rating A is not offered
const NAME_MESSAGE = 'Bitte geben Sie den Namen an.';

const optionsOf = (locator) => locator.locator('option').allTextContents();

test('E01 editing a supplier: the changes are stored and the list says so', async ({ page }) => {
  await openSupplier(page, active);
  await page.getByLabel('Name', { exact: true }).fill('Bergmann & Töchter KG');
  await page.getByLabel('Ort').fill('Lübeck');
  await page.getByLabel('Telefon').fill('0451 998877');
  await page.getByLabel('Zahlungsziel').selectOption('Vorkasse');
  await save(page);
  await expect(page.getByText('Lieferant L-10002 gespeichert.')).toBeVisible();
  await expect(row(page, 'L-10002')).toContainText('Bergmann & Töchter KG');
  await expect(row(page, 'L-10002')).toContainText('Lübeck');

  await openSupplier(page, { ...active, name: 'Bergmann & Töchter KG' });
  await expect(page.getByLabel('Telefon')).toHaveValue('0451 998877');
  await expect(page.getByLabel('Zahlungsziel')).toHaveValue('Vorkasse');
  await expect(page.getByLabel('E-Mail')).toHaveValue('einkauf@lieferant2.example');
});

test('E02 a missing name and a malformed e-mail address are named, and nothing is stored', async ({ page }) => {
  await openSupplier(page, active);
  await page.getByLabel('Name', { exact: true }).fill('');
  await page.getByLabel('E-Mail').fill('keine-adresse');
  await page.getByLabel('Ort').fill('Kiel');
  await save(page);
  await expect(page.getByText(NAME_MESSAGE)).toBeVisible();
  await expect(page.getByText('Die E-Mail-Adresse ist ungültig.')).toBeVisible();

  await openList(page);
  await search(page, 'L-10002');
  await expect(row(page, 'L-10002')).toContainText(active.name);
  await expect(row(page, 'L-10002')).toContainText(active.city);
});

test('E03 amounts are typed the German way: "2.500,50" and "1500,5" are stored as such', async ({ page }) => {
  await openSupplier(page, active);
  await page.getByLabel('Bestelllimit').fill('2.500,50');
  await save(page);
  await expect(row(page, 'L-10002')).toContainText('2.500,50 €');

  await openSupplier(page, active);
  await expect(page.getByLabel('Bestelllimit')).toHaveValue('2.500,50');
  await page.getByLabel('Bestelllimit').fill('1500,5');
  await save(page);
  await expect(row(page, 'L-10002')).toContainText('1.500,50 €');
});

test('E04 "750.50" is not a German amount: it is refused, not read as 75.050', async ({ page }) => {
  await openSupplier(page, active);
  await page.getByLabel('Bestelllimit').fill('750.50');
  await save(page);
  await expect(page.getByText('Das Bestelllimit muss ein Betrag zwischen 0 und 100.000 sein.')).toBeVisible();

  await openList(page);
  await search(page, 'L-10002');
  await expect(row(page, 'L-10002')).toContainText('1.500,00 €');
});

test('E05 pressing Enter in a field saves the form', async ({ page }) => {
  await openSupplier(page, active);
  await page.getByLabel('Telefon').fill('040 123456');
  await page.getByLabel('Telefon').press('Enter');
  await expect(page.getByText('Lieferant L-10002 gespeichert.')).toBeVisible();
  await expect(row(page, 'L-10002')).toContainText('aktiv');

  await openSupplier(page, active);
  await expect(page.getByLabel('Telefon')).toHaveValue('040 123456');
});

test('E06 the supplier number is shown but cannot be changed, not even by a request that sends another one', async ({ page }) => {
  await openSupplier(page, active);
  await expect(page.getByLabel('Nummer')).not.toBeEditable();
  await page.getByLabel('Nummer').evaluate((input) => {
    input.removeAttribute('readonly');
    input.removeAttribute('disabled');
    input.value = 'L-99999';
  });
  await page.getByLabel('Telefon').fill('040 555');
  await save(page);
  await page.waitForLoadState();

  await openList(page);
  await search(page, 'L-99999');
  await expect(page.getByText('0 Lieferanten', { exact: true })).toBeVisible();
  await search(page, 'L-10002');
  await expect(row(page, 'L-10002')).toContainText(active.name);
});

test('E07 limit and bank details of a blocked supplier are greyed out, and saving the form keeps them', async ({ page }) => {
  await openSupplier(page, blocked);
  await expect(page.getByLabel('Bestelllimit')).toBeDisabled();
  await expect(page.getByLabel('IBAN')).toBeDisabled();
  await expect(page.getByLabel('Bestelllimit')).toHaveValue('3.500,50');
  await expect(page.getByLabel('IBAN')).toHaveValue(blocked.iban);
  await page.getByLabel('Telefon').fill('089 4711');
  await save(page);
  await expect(page.getByText('Lieferant L-10006 gespeichert.')).toBeVisible();
  await expect(row(page, 'L-10006')).toContainText('3.500,50 €');

  await openSupplier(page, blocked);
  await expect(page.getByLabel('Telefon')).toHaveValue('089 4711');
  await expect(page.getByLabel('Bestelllimit')).toHaveValue('3.500,50');
  await expect(page.getByLabel('IBAN')).toHaveValue(blocked.iban);
});

test('E08 a rating the form does not offer cannot be stored by sending it anyway', async ({ page }) => {
  await openSupplier(page, noBankDetails);
  expect(await optionsOf(page.getByLabel('Einstufung'))).toEqual(['B – Standard', 'C – eingeschränkt']);
  await page.getByLabel('Einstufung').evaluate((select) => {
    select.add(new Option('A – bevorzugt', 'A'));
    select.value = 'A';
  });
  await save(page);
  await page.waitForLoadState();

  // The list shows what is stored. The form would hide it: it only offers B and C for this supplier.
  await openList(page);
  await search(page, noBankDetails.number);
  await expect(row(page, noBankDetails.number).getByRole('cell', { name: 'B', exact: true })).toBeVisible();
});

test('E09 choosing a product group fills the subgroups at once: no messages, nothing stored, typed text kept', async ({ page }) => {
  await openList(page);
  await action(page, 'Neuer Lieferant').click();
  await expect(page.getByRole('heading', { name: 'Neuer Lieferant' })).toBeVisible();
  expect(await optionsOf(page.getByLabel('Untergruppe'))).toEqual(subcategories.Werkzeug);
  await page.getByLabel('Ort').fill('Kiel');
  await page.getByLabel('Warengruppe').selectOption('Verpackung');
  await expect(page.getByLabel('Untergruppe').locator('option').first()).toHaveText('Kartonagen');
  expect(await optionsOf(page.getByLabel('Untergruppe'))).toEqual(subcategories.Verpackung);
  await expect(page.getByLabel('Ort')).toHaveValue('Kiel');
  await expect(page.getByLabel('Warengruppe')).toHaveValue('Verpackung');
  await expect(page.getByText(NAME_MESSAGE)).toBeHidden();

  await openList(page);
  await expect(page.getByText('37 Lieferanten', { exact: true })).toBeVisible();
});

test('E10 a new supplier gets the next number and appears in the list', async ({ page }) => {
  await openList(page);
  await action(page, 'Neuer Lieferant').click();
  await page.getByLabel('Name', { exact: true }).fill('Lorenz Stahlhandel GmbH');
  await page.getByLabel('Ort').fill('Kiel');
  await page.getByLabel('Warengruppe').selectOption('Dienstleistung');
  await expect(page.getByLabel('Untergruppe').locator('option').first()).toHaveText('Wartung');
  await page.getByLabel('Untergruppe').selectOption('Transport');
  await page.getByLabel('Bestelllimit').fill('250,00');
  await save(page);
  await expect(page.getByText('Lieferant L-10038 angelegt.')).toBeVisible();
  await expect(page.getByText('38 Lieferanten', { exact: true })).toBeVisible();

  const created = { number: 'L-10038', name: 'Lorenz Stahlhandel GmbH' };
  await openSupplier(page, created);
  await expect(page.getByLabel('Untergruppe')).toHaveValue('Transport');
  await expect(page.getByLabel('Einstufung')).toHaveValue('B');
  await expect(page.getByLabel('Bestelllimit')).toHaveValue('250,00');
});

test('E11 two people edit the same supplier: the second one to save is told, and does not overwrite the first', async ({ context }) => {
  const first = await context.newPage();
  const second = await context.newPage();
  await openSupplier(first, active);
  await openSupplier(second, active);

  await first.getByLabel('Ort').fill('Rostock');
  await save(first);
  await expect(first.getByText('Lieferant L-10002 gespeichert.')).toBeVisible();

  await second.getByLabel('Telefon').fill('0381 000');
  await save(second);
  await expect(second.getByText(/inzwischen von jemand anderem geändert/)).toBeVisible();

  await openSupplier(first, active);
  await expect(first.getByLabel('Ort')).toHaveValue('Rostock');
  await expect(first.getByLabel('Telefon')).toHaveValue(active.phone);
});

test('E12 "Sperren" on the form blocks at once, freezes limit and bank details, withdraws rating A; "Entsperren" undoes it', async ({ page }) => {
  const preferred = suppliers[6]; // L-10007, rating A
  await openSupplier(page, preferred);
  await expect(page.getByLabel('Einstufung')).toHaveValue('A');
  await action(page, 'Sperren').click();
  await expect(page.getByText('Lieferant L-10007 gesperrt.')).toBeVisible();
  await expect(page.getByLabel('IBAN')).toBeDisabled();
  await expect(page.getByLabel('Bestelllimit')).toBeDisabled();
  expect(await optionsOf(page.getByLabel('Einstufung'))).toEqual(['B – Standard', 'C – eingeschränkt']);
  await expect(page.getByLabel('Einstufung')).toHaveValue('B');

  await action(page, 'Entsperren').click();
  await expect(page.getByText('Lieferant L-10007 entsperrt.')).toBeVisible();
  await expect(page.getByLabel('IBAN')).toBeEnabled();
  expect(await optionsOf(page.getByLabel('Einstufung'))).toEqual(['A – bevorzugt', 'B – Standard', 'C – eingeschränkt']);

  await openList(page);
  await search(page, 'L-10007');
  await expect(row(page, 'L-10007')).toContainText('aktiv');
});

test('E13 deleting asks first: "no" keeps the supplier, "yes" removes it', async ({ page }) => {
  await openSupplier(page, active);
  page.once('dialog', (dialog) => {
    expect(dialog.message()).toBe('Lieferant wirklich löschen?');
    dialog.dismiss();
  });
  await action(page, 'Löschen').click();
  await expect(page.getByLabel('Nummer')).toHaveValue('L-10002');

  page.once('dialog', (dialog) => dialog.accept());
  await action(page, 'Löschen').click();
  await expect(page.getByText('Lieferant L-10002 gelöscht.')).toBeVisible();
  await expect(page.getByText('36 Lieferanten', { exact: true })).toBeVisible();
});

test('E14 "Abbrechen" goes back to the list without storing, even when the form is not valid', async ({ page }) => {
  await openSupplier(page, active);
  await page.getByLabel('Name', { exact: true }).fill('');
  await action(page, 'Abbrechen').click();
  await expect(page.getByText('37 Lieferanten', { exact: true })).toBeVisible();
  await expect(row(page, 'L-10002')).toContainText(active.name);
});
