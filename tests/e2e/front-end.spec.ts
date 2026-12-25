import { check, expect, file, open, test } from './studio';

// The browser marks these tickets, so the browser has to prove that the marking is fair.
test.beforeAll(async ({ studio }) => void (await studio.call('PUT', '/api/game', { name: 'Ada', unlockAll: true })));

const balance = file('ng-balance', 'solution');
const pay = file('ng-quick-pay', 'solution');
const site = file('responsive', 'solution');

/** Fails when the text to replace is not there, because then the test would test nothing. */
function swap(code: string, from: string, to: string) {
  expect(code).toContain(from);
  return code.replace(from, to);
}

const mistakes: [quest: string, name: string, code: () => string, complaint: string][] = [
  ['ng-balance', 'ignores a failed request', () => swap(balance, "error: () => this.state.set('failed'),", ''), 'After a 503'],
  ['ng-balance', 'asks the bank twice', () => swap(balance, 'constructor() {', "constructor() { this.http.get('/bank/accounts').subscribe();"), 'sent 2 times'],
  ['ng-balance', 'has a type error', () => swap(balance, "this.state.set('ready')", "this.state.set('done')"), 'not assignable'],
  ['ng-quick-pay', 'makes a new key for each attempt', () => swap(pay, "{ 'Idempotency-Key': this.key }", "{ 'Idempotency-Key': crypto.randomUUID() }"), 'pays twice'],
  ['ng-quick-pay', 'uses one key for ever', () => swap(pay, '        this.key = crypto.randomUUID();\n', ''), 'would ignore it'],
  ['ng-quick-pay', 'lets an impatient thumb through', () => swap(swap(pay, 'this.form.invalid || this.sending()', 'this.form.invalid'), ' || sending()', ''), 'Tapping twice'],
  ['responsive', 'has pale grey text', () => swap(site, '#55636f', '#a9b3bb'), 'contrast'],
  ['responsive', 'has links that are hard to hit', () => swap(site, 'min-height: 44px;', ''), 'px high'],
  ['responsive', 'does not fit on a phone', () => swap(site, 'repeat(auto-fit, minmax(min(100%, 17rem), 1fr))', 'repeat(2, 1fr)'), '360 px'],
];

for (const quest of ['ng-balance', 'ng-quick-pay', 'responsive']) {
  test(`${quest}: the solution passes, the starter and common mistakes do not`, async ({ page }) => {
    await open(page, quest);
    expect((await check(page, file(quest, 'starter'))).headline).toContain('failed');
    for (const [, name, code, complaint] of mistakes.filter((m) => m[0] === quest)) {
      const result = await check(page, code());
      expect(result.problems, `code that ${name}`).toContain(complaint);
    }
    expect((await check(page, file(quest, 'solution'))).headline).toContain('All tests pass');
  });
}

test('a shipped component appears on the phone, and the website at /site', async ({ page, studio }) => {
  await studio.ship('health', 'accounts');
  for (const [quest, code] of [['ng-balance', balance], ['responsive', site]] as const) {
    await open(page, quest);
    await check(page, code);
    await page.getByRole('button', { name: 'Ship it' }).click();
    await expect(page.getByRole('dialog')).toContainText('It is live', { timeout: 30_000 });
    await page.keyboard.press('Escape');
  }
  await expect(page.locator('.phone')).toContainText('Built by you');
  await page.locator('.phone').getByRole('button', { name: 'Hide balances' }).click();
  await expect(page.locator('.phone').getByRole('button', { name: 'Show balances' })).toBeVisible();

  await page.goto('/site');
  await expect(page.locator('h1')).toBeVisible();
});
