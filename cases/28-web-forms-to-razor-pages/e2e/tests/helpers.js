const { expect } = require('@playwright/test');

// Before each test: the same 37 suppliers.
async function reset(request) {
  const response = await request.post('/test-hooks/reset');
  expect(response.ok()).toBeTruthy();
}

// Something the user clicks to make the application do something. The tests do not care whether it is drawn as a
// button or as a link, only what it is called.
function action(scope, name) {
  return scope.getByRole('button', { name, exact: true }).or(scope.getByRole('link', { name, exact: true }));
}

const dataRows = (page) => page.getByRole('row').filter({ hasText: /L-\d{5}/ });
const row = (page, number) => page.getByRole('row').filter({ hasText: number });

async function numbersShown(page) {
  const texts = await dataRows(page).allTextContents();
  return texts.map((text) => text.match(/L-\d{5}/)[0]);
}

async function openList(page) {
  await page.goto('/');
  await page.getByRole('link', { name: 'Lieferanten', exact: true }).click();
  await expect(page.getByRole('heading', { name: 'Lieferanten', exact: true })).toBeVisible();
}

async function search(page, text) {
  await page.getByLabel('Suche').fill(text);
  await action(page, 'Suchen').click();
  await expect(page.getByText(/^\d+ Lieferanten$/)).toBeVisible();
}

// The way a user gets to a supplier: find it in the list, click its name.
async function openSupplier(page, supplier) {
  await openList(page);
  await search(page, supplier.number);
  await row(page, supplier.number).getByRole('link', { name: supplier.name, exact: true }).click();
  await expect(page.getByLabel('Nummer')).toHaveValue(supplier.number);
}

async function save(page) {
  await action(page, 'Speichern').click();
}

module.exports = { reset, action, dataRows, row, numbersShown, openList, search, openSupplier, save };
