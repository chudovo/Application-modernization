// What a user of the order entry screen sees and does. The same file runs against the jQuery application and
// against the React ones. It knows only what is on the page: texts, the data-test attributes, where the cursor
// is, and what reached the server.
const { test, expect } = require('@playwright/test');

const column = (page, name) => page.locator(`[data-test="row"] [data-test="${name}"]`);
const line = (page, index) => page.locator('[data-test="line"]').nth(index);
const serverLog = async (request) => (await (await request.get('/api/_log')).json());
const sent = async (request, method) => (await serverLog(request)).filter((entry) => entry.method === method);

async function open(page) {
  await page.goto('/');
  await expect(column(page, 'customer')).toHaveCount(3);
}

async function fillLine(page, index, sku, qty, price) {
  await line(page, index).locator('[data-test="sku"]').fill(sku);
  await line(page, index).locator('[data-test="qty"]').fill(qty);
  await line(page, index).locator('[data-test="price"]').fill(price);
}

test.beforeEach(async ({ request }) => {
  await request.post('/api/_reset');
});

test.describe('the list', () => {
  test('shows every order with its total and the express mark', async ({ page }) => {
    await open(page);

    await expect(column(page, 'customer')).toHaveText(['Anna Schmidt', 'Bernd Meier', 'Anja Roth']);
    await expect(column(page, 'order-total').first()).toContainText('1.249,50');
    await expect(column(page, 'order-express')).toHaveText(['', 'express', '']);
  });

  test('amounts are rounded and written character for character as before', async ({ page }) => {
    await open(page);

    // Order 3 is half a unit at 698.01, which the server sends as 349.005.
    expect(await column(page, 'order-total').allTextContents()).toEqual(['1.249,50 €', '89,00 €', '349,00 €']);
  });

  test('a note keeps its line breaks, and markup in a note is shown as text', async ({ page }) => {
    await open(page);

    expect(await column(page, 'order-note').nth(0).innerText()).toBe('Ring twice.\nBack entrance.');

    const withMarkup = column(page, 'order-note').nth(1);
    await expect(withMarkup).toHaveText('<b>Fragile</b> <img src=x onerror="window.hacked=true">');
    expect(await withMarkup.locator('b, img').count()).toBe(0);
    expect(await page.evaluate(() => window.hacked)).toBeUndefined();
  });

  test('search shows the answer to what was typed last, even when an earlier answer arrives later', async ({ page }) => {
    await open(page);

    // The server needs 400 ms for a one-letter search and answers the longer ones at once.
    await page.locator('[data-test="search"]').pressSequentially('Anj');
    await expect(column(page, 'customer')).toHaveText(['Anja Roth']);

    await page.waitForTimeout(700);   // by now the answer to "A" has arrived as well
    await expect(column(page, 'customer')).toHaveText(['Anja Roth']);
  });

  test('"Working…" is shown while a request is running', async ({ page }) => {
    await open(page);
    await expect(page.locator('[data-test="busy"]')).toBeHidden();

    await page.locator('[data-test="search"]').fill('B');
    await expect(page.locator('[data-test="busy"]')).toBeVisible();

    await expect(column(page, 'customer')).toHaveText(['Bernd Meier']);
    await expect(page.locator('[data-test="busy"]')).toBeHidden();
  });

  test('Delete asks first, removes the order and says so; Cancel sends nothing', async ({ page, request }) => {
    await open(page);

    page.once('dialog', (dialog) => dialog.dismiss());
    await page.locator('[data-test="row"]').nth(1).locator('[data-test="delete"]').click();
    await expect(column(page, 'customer')).toHaveCount(3);
    expect(await sent(request, 'DELETE')).toHaveLength(0);

    page.once('dialog', (dialog) => { expect(dialog.message()).toBe('Delete order 2?'); dialog.accept(); });
    await page.locator('[data-test="row"]').nth(1).locator('[data-test="delete"]').click();

    await expect(page.locator('[data-test="message"]')).toHaveText('Order 2 deleted');
    await expect(column(page, 'customer')).toHaveText(['Anna Schmidt', 'Anja Roth']);
  });
});

test.describe('the form', () => {
  test('the total follows the lines as they are typed, with a decimal comma', async ({ page }) => {
    await open(page);

    await fillLine(page, 0, 'A-100', '2,5', '10,00');
    await expect(line(page, 0).locator('[data-test="line-total"]')).toHaveText('25,00 €');

    await page.locator('[data-test="add-line"]').click();
    await fillLine(page, 1, 'B-220', '3', '1.5');
    await expect(page.locator('[data-test="total"]')).toHaveText('29,50 €');

    await line(page, 1).locator('[data-test="qty"]').fill('abc');   // not a number counts as nothing
    await expect(page.locator('[data-test="total"]')).toHaveText('25,00 €');
  });

  test('Add line puts the cursor into the new line, Remove takes out that line and no other', async ({ page }) => {
    await open(page);
    await fillLine(page, 0, 'A-100', '1', '10');

    await page.locator('[data-test="add-line"]').click();
    await expect(line(page, 1).locator('[data-test="sku"]')).toBeFocused();
    await page.keyboard.type('B-220');   // a user who enters orders all day does not reach for the mouse here
    await expect(line(page, 1).locator('[data-test="sku"]')).toHaveValue('B-220');
    await line(page, 1).locator('[data-test="qty"]').fill('2');
    await line(page, 1).locator('[data-test="price"]').fill('20');

    await line(page, 0).locator('[data-test="remove-line"]').click();
    await expect(page.locator('[data-test="line"]')).toHaveCount(1);
    await expect(line(page, 0).locator('[data-test="sku"]')).toHaveValue('B-220');
    await expect(page.locator('[data-test="total"]')).toHaveText('40,00 €');
  });

  test('Save stores the order as the server expects it, shows it in the list and empties the form', async ({ page, request }) => {
    await open(page);
    await page.locator('[data-test="customer-name"]').fill('Clara & Söhne GmbH');
    await page.locator('[data-test="express"]').check();
    await page.locator('[data-test="note"]').fill('Before 10 am');
    await fillLine(page, 0, 'A-100', '2,5', '10,00');
    await page.locator('[data-test="add-line"]').click();
    await fillLine(page, 1, 'B-220', '1', '4,5');

    await page.locator('[data-test="save"]').click();

    await expect(page.locator('[data-test="message"]')).toHaveText('Saved');
    await expect(column(page, 'customer')).toHaveText(['Anna Schmidt', 'Bernd Meier', 'Anja Roth', 'Clara & Söhne GmbH']);
    await expect(column(page, 'order-total').nth(3)).toHaveText('29,50 €');
    await expect(column(page, 'order-express').nth(3)).toHaveText('express');

    const [post] = await sent(request, 'POST');
    expect(post.fields).toEqual({
      customer: 'Clara & Söhne GmbH', express: '1', note: 'Before 10 am',
      lines: { 0: { sku: 'A-100', qty: '2.5', price: '10' }, 1: { sku: 'B-220', qty: '1', price: '4.5' } },
    });
    expect(post.csrf).toBe('token-123');
    expect(post.fromScript).toBe(true);

    await expect(page.locator('[data-test="customer-name"]')).toHaveValue('');
    await expect(page.locator('[data-test="express"]')).not.toBeChecked();
    await expect(page.locator('[data-test="line"]')).toHaveCount(1);
    await expect(line(page, 0).locator('[data-test="sku"]')).toHaveValue('');
  });

  test('Enter in the customer field saves', async ({ page }) => {
    await open(page);
    await fillLine(page, 0, 'A-100', '1', '10');
    await page.locator('[data-test="customer-name"]').fill('Dora Klein');

    await page.locator('[data-test="customer-name"]').press('Enter');

    await expect(page.locator('[data-test="message"]')).toHaveText('Saved');
    await expect(column(page, 'customer')).toHaveCount(4);
  });

  test('a double click on Save stores one order', async ({ page, request }) => {
    await open(page);
    await page.locator('[data-test="customer-name"]').fill('Dora Klein');
    await fillLine(page, 0, 'A-100', '1', '10');

    await page.locator('[data-test="save"]').dblclick();

    await expect(page.locator('[data-test="message"]')).toHaveText('Saved');
    await page.waitForTimeout(500);
    expect(await sent(request, 'POST')).toHaveLength(1);
    await expect(column(page, 'customer')).toHaveCount(4);
  });

  test('what the server rejects is shown next to the field, and nothing says "Saved"', async ({ page }) => {
    await open(page);

    await page.locator('[data-test="save"]').click();

    await expect(page.locator('[data-test="error-customer"]')).toHaveText('Customer is required');
    await expect(page.locator('[data-test="error-lines"]')).toHaveText('At least one line with an article and a quantity');
    await expect(page.locator('[data-test="message"]')).not.toHaveText('Saved');
    await expect(page.locator('[data-test="save"]')).toBeEnabled();

    await page.locator('[data-test="customer-name"]').fill('Dora Klein');
    await fillLine(page, 0, 'A-100', '1', '10');
    await page.locator('[data-test="save"]').click();
    await expect(page.locator('[data-test="message"]')).toHaveText('Saved');
    await expect(page.locator('[data-test="error-customer"]')).toHaveText('');
  });
});

test.describe('the session', () => {
  test('when the session has run out, the page says so and offers the sign-in page', async ({ page, request }) => {
    await open(page);
    await request.post('/api/_expire');

    await page.locator('[data-test="search"]').fill('Anna');

    await expect(page.locator('[data-test="session-expired"]')).toBeVisible();
    await expect(page.locator('[data-test="session-expired"]')).toContainText('Your session has expired');
    await page.locator('[data-test="session-expired"] a').click();
    await expect(page.locator('[data-test="login"]')).toHaveText('Sign in');
  });
});
