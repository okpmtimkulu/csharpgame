import { expect, file, open, test, write } from './studio';

test('a new engineer ships the first ticket and wakes the phone up', async ({ page }) => {
  await page.goto('/');
  await page.getByLabel('What do we call you?').fill('Ada');
  await page.getByRole('button', { name: 'Start my first day' }).click();
  await expect(page.locator('.phone')).toContainText('The app has no bank to talk to');

  await page.getByRole('link', { name: /Is this thing on/ }).click();
  await expect(page.locator('.monaco-editor .view-line').first()).toBeVisible({ timeout: 30_000 });
  await page.getByRole('button', { name: 'Run tests' }).click();
  await expect(page.locator('.headline')).toContainText('failed', { timeout: 30_000 });

  await write(page, file('health', 'solution'));
  await page.getByRole('button', { name: 'Ship it' }).click();
  await expect(page.getByRole('dialog')).toContainText('It is live', { timeout: 30_000 });
  await expect(page.getByRole('dialog')).toContainText('+104 XP');
  await page.keyboard.press('Escape');
  await expect(page.locator('.phone')).not.toContainText('The app has no bank to talk to');
});

test('the editor explains a compile error and completes code', async ({ page }) => {
  await open(page, 'health');
  await write(page, 'using Kestrel.Bank;\n\npublic class Broken : IBankModule\n{\n    public void Map(IEndpointRouteBuilder app)\n    {\n        app.MapGe("/health", () => 1);\n    }\n}\n');
  await expect(page.locator('.squiggly-error')).toBeVisible();

  await page.evaluate(() => {
    const editor = (window as any).monaco.editor.getEditors()[0];
    editor.setPosition({ lineNumber: 7, column: 18 });
    editor.focus();
  });
  await page.keyboard.press('Control+Space');
  await expect(page.locator('.suggest-widget')).toContainText('MapGet');
});

test('a review ticket rewards the right line and punishes a guess', async ({ page, studio }) => {
  await studio.call('PUT', '/api/game', { unlockAll: true });
  await page.goto('/ticket/review-export');
  await expect(page.locator('.view-line').first()).toBeVisible({ timeout: 30_000 });
  await page.locator('.view-line', { hasText: '/export' }).click();
  await expect(page.getByText('Nobody has to sign in')).toBeVisible();
  await expect(page.getByText('1 of 5 found')).toBeVisible();
  await page.locator('.view-line').first().click();
  await expect(page.getByText('Nothing wrong there')).toBeVisible();
});
