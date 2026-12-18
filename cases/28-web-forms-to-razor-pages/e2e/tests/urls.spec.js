const { test, expect } = require('@playwright/test');
const { reset } = require('./helpers');

test.beforeEach(async ({ request }) => { await reset(request); });

// Bookmarks, links in e-mails, the shortcut on the purchasing department's desktops.
test('U01 the addresses people have saved still open the same pages', async ({ page }) => {
  await page.goto('/Default.aspx');
  await expect(page.getByText('37 Lieferanten, davon 6 gesperrt.')).toBeVisible();

  await page.goto('/Suppliers.aspx');
  await expect(page.getByText('37 Lieferanten', { exact: true })).toBeVisible();

  await page.goto('/SupplierEdit.aspx?id=7');
  await expect(page.getByLabel('Nummer')).toHaveValue('L-10007');

  await page.goto('/supplieredit.aspx?ID=12');
  await expect(page.getByLabel('Nummer')).toHaveValue('L-10012');

  await page.goto('/SupplierEdit.aspx');
  await expect(page.getByRole('heading', { name: 'Neuer Lieferant' })).toBeVisible();
});
