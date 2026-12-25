import { HttpBackend, HttpErrorResponse, HttpEvent, HttpRequest, HttpResponse, provideHttpClient } from '@angular/common/http';
import { ApplicationRef, ComponentRef, EnvironmentInjector, Injectable, createComponent, createEnvironmentInjector, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { BrowserCheck, TestOutcome } from './models';
import { instantiate } from './player-component';

/** Answers the requests of a component under test, whenever the test says so. */
class FakeBank implements HttpBackend {
  readonly calls: { request: HttpRequest<unknown>; answer: (status: number, body: unknown) => void }[] = [];

  handle(request: HttpRequest<unknown>): Observable<HttpEvent<unknown>> {
    return new Observable(observer => {
      this.calls.push({
        request,
        answer: (status, body) => {
          if (status < 400) { observer.next(new HttpResponse({ status, body, url: request.url })); observer.complete(); }
          else observer.error(new HttpErrorResponse({ status, error: body, url: request.url, statusText: 'Refused by the test' }));
        },
      });
    });
  }
  to(method: string, url: string) { return this.calls.filter(c => c.request.method === method && c.request.url.replace(/^https?:\/\/[^/]+/, '').split('?')[0] === url); }
}

class Failure extends Error {}
const expect = (truth: unknown, message: string) => { if (!truth) throw new Failure(message); };
const settle = (ms = 25) => new Promise<void>(resolve => setTimeout(resolve, ms));
const digits = (text: string | null | undefined) => (text ?? '').replace(/[^\d]/g, '');

interface Stage { host: HTMLElement; bank: FakeBank; text: () => string; one: <T extends HTMLElement>(selector: string) => T | null; all: <T extends HTMLElement>(selector: string) => T[]; button: (name: RegExp) => HTMLButtonElement | undefined }
interface Check { name: string; bonus?: boolean; run: (open: () => Promise<Stage>) => Promise<void> }

const accounts = [{ id: 1, name: 'Everyday', balance: 1204.5 }, { id: 2, name: 'Rainy day', balance: 98000.25 }, { id: 3, name: 'Credit', balance: -310.1 }];
const people = [{ id: 7, name: 'Sipho Mabaso' }, { id: 9, name: 'Oak & Ash Joinery' }];

const balanceCard: Check[] = [
  {
    name: 'Asks /bank/accounts once', run: async open => {
      const s = await open();
      expect(s.bank.to('GET', '/bank/accounts').length === 1, `GET /bank/accounts was sent ${s.bank.to('GET', '/bank/accounts').length} times. It should be sent once, when the component starts.`);
      expect(s.bank.calls.length === 1, 'The component sent other requests too.');
    },
  },
  {
    name: 'Lists every account with its balance', run: async open => {
      const s = await open(); s.bank.calls[0]?.answer(200, accounts); await settle();
      const rows = s.all('li');
      expect(rows.length === 3, `Three accounts should give three <li> elements. There are ${rows.length}. If the data arrived but the page did not change, keep it in a signal.`);
      for (const [i, a] of accounts.entries()) {
        expect(rows[i].textContent?.includes(a.name), `Row ${i + 1} does not show the name ${a.name}.`);
        expect(digits(rows[i].textContent).includes(digits(Math.abs(a.balance).toFixed(2))), `Row ${i + 1} should show ${a.balance.toFixed(2)}, with cents. It shows "${rows[i].textContent?.trim()}".`);
      }
    },
  },
  {
    name: 'Shows the total', run: async open => {
      const s = await open(); s.bank.calls[0]?.answer(200, accounts); await settle();
      const total = s.one('.total');
      expect(total, 'There is no element with the class total.');
      expect(digits(total!.textContent).includes('9889465'), `The total should be 98 894.65. It shows "${total!.textContent?.trim()}".`);
    },
  },
  {
    name: 'Hides and shows the amounts', run: async open => {
      const s = await open(); s.bank.calls[0]?.answer(200, accounts); await settle();
      const hide = s.button(/hide balances/i);
      expect(hide, 'There is no button that says "Hide balances".');
      hide!.click(); await settle();
      const left = digits(s.text());
      expect(!left.includes('120450') && !left.includes('9800025') && !left.includes('9889465'), 'The amounts are still in the page after hiding them. A screen reader would read them out.');
      const show = s.button(/show balances/i);
      expect(show, 'After hiding, the button should say "Show balances".');
      show!.click(); await settle();
      expect(digits(s.text()).includes('9889465'), 'The amounts do not come back after "Show balances".');
    },
  },
  {
    name: 'Says what it is doing while it loads, and when there is nothing', run: async open => {
      const s = await open();
      expect(/loading/i.test(s.text()), 'Before the answer arrives, the component should say "Loading".');
      s.bank.calls[0]?.answer(200, []); await settle();
      expect(!/loading/i.test(s.text()), 'It still says "Loading" after the answer arrived.');
      expect(/no accounts yet/i.test(s.text()), 'With no accounts it should say "No accounts yet".');
    },
  },
  {
    name: 'Tells the client when the request fails', run: async open => {
      const s = await open(); s.bank.calls[0]?.answer(503, { title: 'Down' }); await settle();
      const alert = s.one('[role="alert"]');
      expect(alert?.textContent?.trim(), 'After a 503 there should be an element with role="alert" and a message.');
      expect(!/loading/i.test(s.text()), 'It still says "Loading" after the request failed.');
    },
  },
  {
    name: 'The error message is for people, not for engineers', bonus: true, run: async open => {
      const s = await open(); s.bank.calls[0]?.answer(503, { title: 'Down' }); await settle();
      const text = s.one('[role="alert"]')?.textContent ?? '';
      expect(text.trim() && !/503|http|undefined|\[object|failure response/i.test(text), `Clients would read "${text.trim()}". Say what they can do instead.`);
      expect(!s.one('li') && !s.one('.total'), 'Do not show a list or a total when the accounts could not be loaded. A total of R 0.00 scares people.');
    },
  },
];

function type(field: HTMLInputElement | HTMLSelectElement, value: string) {
  field.value = value;
  field.dispatchEvent(new Event('input', { bubbles: true }));
  field.dispatchEvent(new Event('change', { bubbles: true }));
}

async function fill(s: Stage, amount = '150', reference = 'Lunch') {
  s.bank.to('GET', '/bank/beneficiaries')[0]?.answer(200, people); await settle();
  const select = s.one<HTMLSelectElement>('select');
  expect(select, 'There is no <select> to choose a beneficiary.');
  const option = [...select!.options].find(o => o.textContent?.includes('Sipho'));
  expect(option, 'The <select> does not offer the beneficiaries that the bank returned.');
  select!.selectedIndex = option!.index; select!.dispatchEvent(new Event('change', { bubbles: true }));
  const inputs = s.all<HTMLInputElement>('input');
  const money = inputs.find(i => i.type === 'number') ?? inputs[0];
  const note = inputs.find(i => i !== money);
  expect(money && note, 'There should be an input for the amount and one for the reference.');
  type(money, amount); type(note!, reference); await settle();
}
const pay = (s: Stage) => s.all<HTMLButtonElement>('button').find(b => /pay|sending|busy/i.test(b.textContent ?? '')) ?? s.one<HTMLButtonElement>('button[type="submit"], button');
const posts = (s: Stage) => s.bank.to('POST', '/bank/payments');

const quickPay: Check[] = [
  {
    name: 'Offers the beneficiaries', run: async open => {
      const s = await open();
      expect(s.bank.to('GET', '/bank/beneficiaries').length === 1, 'GET /bank/beneficiaries should be sent once, when the component starts.');
      await fill(s);
    },
  },
  {
    name: 'Pay stays disabled until the form is right', run: async open => {
      const s = await open();
      expect(pay(s)?.disabled, 'Pay should be disabled while the form is empty.');
      await fill(s, '0'); expect(pay(s)?.disabled, 'Pay should be disabled for an amount of 0.');
      const s2 = await open(); await fill(s2, '150', 'A reference that is much too long'); expect(pay(s2)?.disabled, 'Pay should be disabled when the reference is longer than 20 characters.');
      const s3 = await open(); await fill(s3); expect(pay(s3) && !pay(s3)!.disabled, 'Pay should be enabled when everything is filled in.');
    },
  },
  {
    name: 'Sends the payment, with an Idempotency-Key', run: async open => {
      const s = await open(); await fill(s); pay(s)?.click(); await settle();
      const call = posts(s)[0];
      expect(call, 'Tapping Pay did not send POST /bank/payments.');
      const body = call.request.body as Record<string, unknown>;
      const right = { fromAccountId: 1, beneficiaryId: 7, amount: 150, reference: 'Lunch', rail: 'eft' };
      for (const [key, value] of Object.entries(right)) expect(body?.[key] === value, `${key} should be ${JSON.stringify(value)}, and it was ${JSON.stringify(body?.[key])}.`);
      expect(call.request.headers.get('Idempotency-Key'), 'The request has no Idempotency-Key header.');
    },
  },
  {
    name: 'A double tap pays once', run: async open => {
      const s = await open(); await fill(s); const button = pay(s)!;
      button.click(); button.click(); s.one('form')?.dispatchEvent(new Event('submit', { bubbles: true, cancelable: true })); await settle();
      expect(posts(s).length === 1, `Tapping twice sent ${posts(s).length} payments. Ignore taps while one is on its way.`);
      expect(pay(s)?.disabled, 'Pay should be disabled while the payment is on its way.');
    },
  },
  {
    name: 'After a failure, trying again uses the same key', run: async open => {
      const s = await open(); await fill(s); pay(s)?.click(); await settle();
      posts(s)[0]?.answer(503, { title: 'Busy' }); await settle();
      expect(s.one('[role="alert"]')?.textContent?.trim(), 'After a failure there should be an element with role="alert" and a message.');
      expect(!pay(s)?.disabled, 'After a failure the client should be able to try again, without filling in the form again.');
      pay(s)?.click(); await settle();
      expect(posts(s).length === 2, 'Trying again did not send a second request.');
      expect(posts(s)[0].request.headers.get('Idempotency-Key') === posts(s)[1].request.headers.get('Idempotency-Key'), 'The second attempt has a new Idempotency-Key. If the first one did go through, the client now pays twice.');
    },
  },
  {
    name: 'The next payment gets a new key', run: async open => {
      const s = await open(); await fill(s); pay(s)?.click(); await settle();
      posts(s)[0]?.answer(201, { id: 'x', status: 'Processing' }); await settle();
      expect(s.one('[role="status"]')?.textContent?.trim(), 'After success there should be an element with role="status" that says so.');
      await fillAgain(s); pay(s)?.click(); await settle();
      expect(posts(s).length === 2, 'A second payment could not be sent after the first one.');
      expect(posts(s)[0].request.headers.get('Idempotency-Key') !== posts(s)[1].request.headers.get('Idempotency-Key'), 'The second payment has the same Idempotency-Key, so the bank would ignore it.');
    },
  },
  {
    name: 'Every field has a label', bonus: true, run: async open => {
      const s = await open(); await fill(s);
      for (const field of s.all<HTMLInputElement>('input, select')) expect(field.labels?.length || field.getAttribute('aria-label') || field.getAttribute('aria-labelledby'), 'A field has no <label>. A placeholder disappears as soon as somebody types.');
      const amount = s.all<HTMLInputElement>('input').find(i => i.type === 'number' || i.inputMode === 'decimal');
      expect(amount, 'Give the amount type="number" or inputmode="decimal", so that phones show the number keys.');
    },
  },
];

async function fillAgain(s: Stage) {
  const select = s.one<HTMLSelectElement>('select')!;
  select.selectedIndex = [...select.options].findIndex(o => o.textContent?.includes('Oak')); select.dispatchEvent(new Event('change', { bubbles: true }));
  const inputs = s.all<HTMLInputElement>('input');
  const money = inputs.find(i => i.type === 'number') ?? inputs[0];
  type(money, '80'); type(inputs.find(i => i !== money)!, 'Shelves'); await settle();
}

const suites: Record<string, { name: string; checks: Check[] }> = {
  'ng-balance': { name: 'BalanceCard', checks: balanceCard },
  'ng-quick-pay': { name: 'QuickPay', checks: quickPay },
};

/** Runs the tests of the front end tickets, in the browser, against the component the player just wrote. */
@Injectable({ providedIn: 'root' })
export class BrowserChecks {
  private readonly app = inject(ApplicationRef);
  private readonly injector = inject(EnvironmentInjector);

  async angular(quest: string, script: string): Promise<TestOutcome[]> {
    const suite = suites[quest];
    const type = instantiate(script, suite.name);
    const outcomes: TestOutcome[] = [];
    for (const check of suite.checks) {
      const opened: (() => void)[] = [];
      const problems: string[] = [];
      const listen = (event: ErrorEvent) => { problems.push((event.error as Error | null)?.message ?? event.message); event.preventDefault(); };
      window.addEventListener('error', listen);
      const start = performance.now();
      let message: string | null = null;
      try {
        await check.run(async () => {
          const bank = new FakeBank();
          const injector = createEnvironmentInjector([provideHttpClient(), { provide: HttpBackend, useValue: bank }], this.injector);
          const host = document.createElement('div');
          host.setAttribute('aria-hidden', 'true');
          host.style.cssText = 'position:fixed;left:-2000px;top:0;width:320px;color:#1d2831';
          document.body.append(host);
          let ref: ComponentRef<unknown> | undefined;
          opened.push(() => { ref?.destroy(); injector.destroy(); host.remove(); });
          ref = createComponent(type, { environmentInjector: injector, hostElement: host });
          this.app.attachView(ref.hostView);
          await settle();
          return {
            host, bank, text: () => host.textContent ?? '', one: s => host.querySelector(s), all: s => [...host.querySelectorAll(s)] as never[],
            button: name => [...host.querySelectorAll('button')].find(b => name.test((b.textContent ?? '') + (b.getAttribute('aria-label') ?? ''))),
          };
        });
      } catch (e) {
        message = e instanceof Failure ? e.message : `Your component threw an error: ${e instanceof Error ? e.message : String(e)}`;
      } finally {
        opened.forEach(close => { try { close(); } catch { /* It is being thrown away. */ } });
        window.removeEventListener('error', listen);
      }
      if (message && problems.length) message += ` In the console: ${problems[0]}`;
      outcomes.push({ name: check.name, kind: 'Browser', passed: message === null, bonus: check.bonus ?? false, message, ms: performance.now() - start, exchanges: [], logs: [] });
    }
    return outcomes;
  }

  /** Lays the page out at several widths and measures it. Scripts in the page do not run. */
  async website(html: string): Promise<TestOutcome[]> {
    const outcomes: TestOutcome[] = [];
    const add = (name: string, message: string | null, bonus = false) => outcomes.push({ name, kind: 'Browser', passed: message === null, bonus, message, ms: 0, exchanges: [], logs: [] });
    const frame = document.createElement('iframe');
    frame.setAttribute('sandbox', 'allow-same-origin');
    frame.setAttribute('aria-hidden', 'true');
    frame.tabIndex = -1;
    frame.style.cssText = 'position:fixed;left:-4000px;top:0;border:0;height:800px;width:360px';
    frame.srcdoc = html;
    const loaded = new Promise(resolve => frame.addEventListener('load', resolve, { once: true }));
    document.body.append(frame);
    try {
      await loaded; await settle(80);
      const page = frame.contentDocument!;
      const at = async (width: number) => { frame.style.width = `${width}px`; await settle(60); return page.documentElement; };
      const sideways = async (width: number) => {
        const root = await at(width);
        if (root.scrollWidth <= width + 1) return null;
        const culprit = [...page.body.querySelectorAll('*')].find(e => e.getBoundingClientRect().right > width + 1);
        return `At ${width} px the page is ${root.scrollWidth} px wide. The first element that sticks out is <${culprit?.tagName.toLowerCase() ?? 'body'}${culprit?.className ? ` class="${culprit.className}"` : ''}>.`;
      };
      add('Fits on a phone of 360 px', await sideways(360));

      const offers = [...page.querySelectorAll<HTMLElement>('.offer')];
      const lefts = () => offers.map(o => Math.round(o.getBoundingClientRect().left));
      const tops = () => offers.map(o => Math.round(o.getBoundingClientRect().top));
      await at(360);
      const column = offers.length === 3 && new Set(lefts()).size === 1 && new Set(tops()).size === 3;
      await at(960);
      const row = offers.length === 3 && new Set(tops()).size === 1 && new Set(lefts()).size === 3;
      add('Three offers: one column on a phone, side by side from 900 px', offers.length !== 3 ? `There should be three elements with the class offer. There are ${offers.length}.` : !column ? 'At 360 px the offers are not in one column.' : !row ? 'At 960 px the offers are not side by side.' : null);

      await at(360);
      // A link in the middle of a sentence cannot be 44 px high, and does not have to be.
      const inSentence = (e: HTMLElement) => e.parentElement?.tagName === 'P' && [...e.parentElement.childNodes].some(n => n.nodeType === 3 && n.textContent?.trim());
      const targets = [...page.querySelectorAll<HTMLElement>('a, button')].filter(e => e.getClientRects().length && !inSentence(e));
      const small = targets.map(e => ({ e, height: e.getBoundingClientRect().height })).find(t => t.height < 43.5);
      add('Links and buttons are at least 44 px high', targets.length === 0 ? 'There are no links or buttons left to tap.' : small ? `"${small.e.textContent?.trim()}" is ${Math.round(small.height)} px high.` : null);

      const weak = [...page.body.querySelectorAll<HTMLElement>('*')].filter(e => [...e.childNodes].some(n => n.nodeType === 3 && n.textContent?.trim()) && e.getClientRects().length)
        .map(e => ({ e, ratio: contrast(e) })).filter(c => c.ratio < 4.5).sort((a, b) => a.ratio - b.ratio)[0];
      add('Text has a contrast of 4.5 to 1', weak ? `"${weak.e.textContent?.trim().slice(0, 40)}" has a contrast of ${weak.ratio.toFixed(1)} to 1.` : null);

      const missing = ['header', 'main', 'footer'].filter(tag => !page.querySelector(tag));
      const headings = page.querySelectorAll('h1').length;
      add('Has a structure that a screen reader can use', missing.length ? `There is no <${missing[0]}>.` : headings !== 1 ? `There should be one <h1>. There are ${headings}.` : !page.documentElement.lang ? 'The <html> element has no lang.' : null);

      const image = page.querySelector('img');
      add('The image has a text alternative', !image ? 'The image is gone.' : !image.alt.trim() ? 'The <img> has no alt text.' : null);

      add('Holds up at every width from 320 to 1600 px', (await sideways(320)) ?? (await sideways(600)) ?? (await sideways(820)) ?? (await sideways(1600)), true);
      const viewport = page.querySelector<HTMLMetaElement>('meta[name="viewport"]');
      add('Tells phones not to pretend to be a desktop', viewport?.content.includes('width=device-width') ? (/maximum-scale=1|user-scalable=no/.test(viewport.content) ? 'Do not stop people from zooming in.' : null) : 'There is no <meta name="viewport" content="width=device-width, initial-scale=1">. A real phone would show the page zoomed out.', true);
    } finally { frame.remove(); }
    return outcomes;
  }
}

function contrast(element: HTMLElement): number {
  const parse = (color: string) => { const [r, g, b, a = 1] = color.match(/[\d.]+/g)?.map(Number) ?? [0, 0, 0, 0]; return { r, g, b, a }; };
  let back = { r: 255, g: 255, b: 255 };
  const layers = [];
  for (let e: Element | null = element; e; e = e.parentElement) { const c = parse(getComputedStyle(e).backgroundColor); layers.push(c); if (c.a === 1) break; }
  for (const c of layers.reverse()) back = { r: c.r * c.a + back.r * (1 - c.a), g: c.g * c.a + back.g * (1 - c.a), b: c.b * c.a + back.b * (1 - c.a) };
  const f = parse(getComputedStyle(element).color);
  const front = { r: f.r * f.a + back.r * (1 - f.a), g: f.g * f.a + back.g * (1 - f.a), b: f.b * f.a + back.b * (1 - f.a) };
  const light = (c: { r: number; g: number; b: number }) => { const [r, g, b] = [c.r, c.g, c.b].map(v => { const s = v / 255; return s <= 0.04045 ? s / 12.92 : ((s + 0.055) / 1.055) ** 2.4; }); return 0.2126 * r + 0.7152 * g + 0.0722 * b; };
  const [a, b] = [light(front), light(back)].sort((x, y) => y - x);
  return (a + 0.05) / (b + 0.05);
}

export const toChecks = (tests: TestOutcome[]): BrowserCheck[] => tests.map(t => ({ name: t.name, passed: t.passed, bonus: t.bonus, message: t.message }));
