import { spawn } from 'node:child_process';
import { mkdtempSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join, resolve } from 'node:path';
import { type Page, test as base, expect } from '@playwright/test';

const root = resolve(import.meta.dirname, '../..');
const content = join(root, 'src/GoLive.Quests/Content');

/** The files of a ticket, such as ('health', 'solution'). */
export function file(quest: string, name: 'starter' | 'solution') {
  const match = readdirSync(join(content, quest)).find((f) => f.startsWith(`${name}.`))!;
  return readFileSync(join(content, quest, match), 'utf8');
}

export class Studio {
  constructor(readonly url: string) {}

  async call<T>(method: string, path: string, body?: unknown): Promise<T> {
    const response = await fetch(this.url + path, { method, headers: { 'content-type': 'application/json' }, body: body === undefined ? undefined : JSON.stringify(body) });
    const text = await response.text();
    if (!response.ok) throw new Error(`${method} ${path} answered ${response.status}: ${text.slice(0, 400)}`);
    return (text ? JSON.parse(text) : undefined) as T;
  }

  /** Ships the reference solutions of these tickets, without the browser. */
  async ship(...quests: string[]) {
    await this.call('PUT', '/api/game', { name: 'Ada', unlockAll: true });
    for (const quest of quests) {
      const release = await this.call<{ shipped: boolean }>('POST', `/api/quests/${quest}/ship`, { code: file(quest, 'solution') });
      expect(release.shipped, `${quest} ships`).toBe(true);
    }
  }
}

/** Starts one studio for each worker, with an empty save. */
export const test = base.extend<{ quiet: void }, { studio: Studio }>({
  studio: [
    async ({}, use, info) => {
      const url = `http://localhost:${5190 + info.parallelIndex}`;
      const save = mkdtempSync(join(tmpdir(), 'golive-e2e-'));
      const folder = join(root, 'src/GoLive.Api');
      const server = spawn('dotnet', [`bin/${process.env['CONFIGURATION'] ?? 'Debug'}/net10.0/GoLive.Api.dll`], { cwd: folder, env: { ...process.env, Urls: url, GoLive__Data: save, ConnectionStrings__Bank: '' } });
      let log = '';
      server.stdout.on('data', (d) => (log += d));
      server.stderr.on('data', (d) => (log += d));
      const started = Date.now();
      while (!(await fetch(`${url}/healthz`).then((r) => r.ok, () => false))) {
        if (server.exitCode !== null || Date.now() - started > 40_000) throw new Error(`The studio did not start. Run "dotnet build src/GoLive.Api" first.\n${log}`);
        await new Promise((r) => setTimeout(r, 200));
      }
      await use(new Studio(url));
      const gone = new Promise((r) => server.once('exit', r));
      server.kill();
      await gone;
      rmSync(save, { recursive: true, force: true });
    },
    { scope: 'worker', timeout: 60_000 },
  ],
  baseURL: async ({ studio }, use) => use(studio.url),
  // A page that throws is a failed test, whatever else went well.
  quiet: [
    async ({ page }, use) => {
      const errors: string[] = [];
      page.on('pageerror', (e) => errors.push(e.message));
      await use();
      expect(errors).toEqual([]);
    },
    { auto: true },
  ],
});

export { expect };

export async function open(page: Page, quest: string) {
  await page.goto(`/ticket/${quest}`);
  await expect(page.locator('.monaco-editor .view-line').first()).toBeVisible({ timeout: 30_000 });
  await expect(page.getByRole('button', { name: 'Run tests' })).toBeEnabled();
}

export async function write(page: Page, code: string) {
  await page.evaluate((text) => (window as unknown as { monaco: { editor: { getEditors(): { setValue(t: string): void }[] } } }).monaco.editor.getEditors()[0]!.setValue(text), code);
}

/** Runs the tests of a ticket. Returns the headline and the messages of whatever failed. */
export async function check(page: Page, code: string) {
  await write(page, code);
  await page.evaluate(() => document.querySelector('.headline')?.classList.replace('headline', 'previous'));
  await page.getByRole('button', { name: 'Run tests' }).click();
  await expect(page.locator('.headline')).toBeVisible({ timeout: 30_000 });
  return { headline: await page.locator('.headline').innerText(), problems: (await page.locator('details.bad p, .issue span').allTextContents()).join('\n') };
}
