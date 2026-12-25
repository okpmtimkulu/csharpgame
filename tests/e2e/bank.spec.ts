import { expect, test } from './studio';

// The phone, the back office and operations, with the player's code in between.
test.beforeAll(async ({ studio }) => {
  test.setTimeout(120_000);
  await studio.ship('health', 'accounts', 'transactions', 'transfers', 'beneficiaries', 'payments', 'aml-rules', 'crm-profile', 'messages', 'onboarding', 'cards', 'programmable-card');
});

test.beforeEach(async ({ page }) => {
  await page.goto('/');
  await expect(page.locator('.phone .tabs')).toBeVisible();
});

test('a payment leaves the account and reaches the payments hub', async ({ page }) => {
  const phone = page.locator('.phone');
  await phone.locator('.tabs button', { hasText: 'Move' }).click();
  await phone.locator('.sheet button', { hasText: 'Pay' }).click();
  await phone.getByLabel('Amount in rand').fill('321.45');
  await phone.getByRole('button', { name: 'Pay', exact: true }).click();
  await expect(phone.locator('.yes')).toContainText('321,45');

  await page.goto('/office/payments');
  await expect(page.locator('main')).toContainText('321,45');
});

test('a message goes to the CRM, and the answer comes back', async ({ page }) => {
  const phone = page.locator('.phone');
  await phone.locator('.tabs button', { hasText: 'You' }).click();
  await phone.locator('.sheet button', { hasText: 'Messages' }).click();
  await phone.getByRole('button', { name: /Send to/ }).click();
  await expect(phone.locator('.yes')).toContainText('Sent');

  await page.getByRole('link', { name: 'Back office', exact: true }).click();
  await page.getByLabel('Reply').first().fill('Done. Enjoy the trip!');
  await page.getByRole('button', { name: 'Send reply' }).first().click();
  await expect(page.locator('main .reply').first()).toContainText('Enjoy the trip');

  await phone.locator('.tabs button', { hasText: 'You' }).click();
  await phone.locator('.sheet button', { hasText: 'Messages' }).click();
  await expect(phone).toContainText('Enjoy the trip');
});

test('a frozen card and the card program both refuse', async ({ page }) => {
  const phone = page.locator('.phone');
  const screen = async (name: string) => {
    await phone.locator('.tabs button', { hasText: 'Cards' }).click();
    await phone.locator('.sheet button', { hasText: name }).click();
  };
  await screen('My cards');
  await phone.getByRole('button', { name: 'Freeze this card' }).first().click();
  await expect(phone.getByRole('button', { name: 'Unfreeze' })).toBeVisible();
  await screen('Tap to pay');
  await phone.getByRole('button', { name: /Truth/ }).click();
  await expect(phone.locator('.till')).toContainText('Card is frozen');

  await screen('My cards');
  await phone.getByRole('button', { name: 'Unfreeze' }).click();
  await expect(phone.getByRole('button', { name: 'Unfreeze' })).toHaveCount(0);
  await screen('Tap to pay');
  await phone.getByRole('button', { name: /Casino/ }).click();
  await expect(phone.locator('.till')).toContainText('Gambling is blocked');
  await phone.getByRole('button', { name: /Truth/ }).click();
  await expect(phone.locator('.till')).toContainText('Approved');
});

test('KYC opens one account, stops one, and sends one to a person', async ({ page }) => {
  const phone = page.locator('.phone');
  await phone.locator('.tabs button', { hasText: 'You' }).click();
  await phone.locator('.sheet button', { hasText: 'Open an account' }).click();
  for (const [who, answer] of [['Amahle', 'Your account number is'], ['Hon', 'One of our bankers will phone you'], ['Viktor', 'We cannot open an account']] as const) {
    await phone.getByRole('button', { name: new RegExp(who) }).click();
    await phone.getByRole('button', { name: 'Open my account' }).click();
    await expect(phone).toContainText(answer);
  }
});

test('breaking the CRM shows on the map, and healing it as well', async ({ page }) => {
  await page.getByRole('link', { name: 'Operations', exact: true }).click();
  await page.getByRole('button', { name: /Dynamics 365/ }).click();
  await page.getByRole('button', { name: 'Down', exact: true }).click();
  await expect(page.getByRole('button', { name: /Dynamics 365/ })).toContainText('Down');
  await page.getByRole('button', { name: 'Healthy' }).click();
  await expect(page.getByRole('button', { name: /Dynamics 365/ })).not.toContainText('Down');
});

test('the API console sends a request and shows where the time went', async ({ page }) => {
  await page.goto('/console');
  await page.getByRole('button', { name: /GET\s*\/accounts$/ }).click();
  await page.getByRole('button', { name: 'Send' }).click();
  await expect(page.getByRole('heading', { name: /Answer/ })).toContainText('200');
  await expect(page.locator('main')).toContainText('Where the time went');
});
