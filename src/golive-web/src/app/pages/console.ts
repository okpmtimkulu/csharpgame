import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Api, explain } from '../core/api';
import { ms, pretty } from '../core/format';
import { Live } from '../core/live';
import { RouteRow, Trace } from '../core/models';
import { southAfricanId } from '../phone/you';
import { Waterfall } from '../ui/waterfall';

/** Something sensible to start with, per endpoint. */
const month = new Date().toISOString().slice(0, 7);
const examples: Record<string, { path?: string; body?: unknown }> = {
  'GET /accounts/{id:int}/transactions': { path: '/accounts/1/transactions?page=1&pageSize=5&search=' },
  'GET /statements/{accountId:int}': { path: `/statements/1?month=${month}` },
  'GET /insights': { path: '/insights?days=30' },
  'POST /transfers': { body: { fromAccountId: 1, toAccountId: 2, amount: 250, reference: 'Rainy day' } },
  'POST /beneficiaries': { body: { name: 'Thabo Nkosi', bankName: 'FNB', branchCode: '250655', accountNumber: '62001234567' } },
  'POST /payments': { body: { fromAccountId: 1, beneficiaryId: 1, amount: 99.5, reference: 'Test', rail: 'eft' } },
  'POST /approvals': { body: { fromAccountId: 1, beneficiaryId: 3, amount: 18500, reference: 'Shop fittings' } },
  'POST /messages': { body: { subject: 'Travelling', body: 'I am in Lisbon next week.' } },
  'POST /onboarding': { body: { fullName: 'Amahle Zulu', idNumber: southAfricanId(1992, 5, 17, 5521), email: 'amahle@example.com' } },
  'PATCH /cards/{id:int}': { body: { isFrozen: true } },
  'POST /cards/{id:int}/tap': { body: { merchant: 'Truth Coffee', mcc: '5814', amount: 42.5, travelMode: false } },
  'POST /fx/quotes': { body: { currency: 'USD', randAmount: 5000 } },
  'POST /loans/quote': { body: { amount: 120000, termMonths: 36, netIncome: 65000 } },
  'POST /vouchers': { body: { accountId: 1, amount: 300 } },
  'POST /support/callback': { body: { idNumber: southAfricanId(1988, 4, 12, 5047), phone: '+27 82 555 0110', topic: 'Lost card' } },
};
interface Answer { status: number; text: string; ms: number; headers: [string, string][] }

@Component({
  selector: 'gl-console',
  imports: [FormsModule, Waterfall],
  template: `
    <section class="routes scroll">
      <h1>API console</h1>
      <p class="muted">Every endpoint that is live right now. Most of them are yours.</p>
      @for (g of groups(); track g.service) {
        <h2>{{ g.service }}</h2>
        @for (r of g.routes; track r.method + r.pattern) {
          <button type="button" [class.on]="chosen() === r" (click)="choose(r)"><b [class]="r.method.toLowerCase()">{{ r.method }}</b><code>{{ clean(r.pattern) }}</code></button>
        }
      } @empty { <p class="muted none">{{ problem() || 'The bank has no endpoints yet. Ship the first ticket.' }}</p> }
    </section>
    <section class="try scroll">
      @if (chosen(); as r) {
        <p class="muted">From the ticket “{{ r.ticket }}”</p>
        <form (ngSubmit)="send()">
          <div class="address"><b [class]="r.method.toLowerCase()">{{ r.method }}</b><input class="box mono" aria-label="Path" name="path" spellcheck="false" [(ngModel)]="path"><button class="btn go" [disabled]="busy()">{{ busy() ? 'Sending…' : 'Send' }}</button></div>
          <div class="options">
            <label class="field">Signed in as <select name="who" [(ngModel)]="who"><option value="naledi">Naledi Dlamini</option><option value="sizwe">Sizwe Mthembu, same company</option><option value="tariq">Tariq Naidoo, another client</option><option value="">Nobody</option></select></label>
            @if (r.method === 'POST') { <label class="field">Idempotency-Key <input class="mono" name="key" [(ngModel)]="key"></label> }
          </div>
          @if (r.method !== 'GET' && r.method !== 'DELETE') { <label class="field">Body <textarea class="mono" name="body" rows="7" spellcheck="false" [(ngModel)]="body"></textarea></label> }
        </form>
        @if (problem()) { <p class="bad" role="alert">{{ problem() }}</p> }
        @if (answer(); as a) {
          <h2>Answer <b [class.bad]="a.status >= 400">{{ a.status }}</b><small class="num muted">{{ ms(a.ms) }}</small></h2>
          @for (h of a.headers; track h[0]) { <p class="head"><code>{{ h[0] }}: {{ h[1] }}</code></p> }
          <pre class="scroll">{{ a.text || '(empty)' }}</pre>
          @if (trace()) { <h2>Where the time went</h2><gl-waterfall [trace]="trace()"/> }
        }
      } @else { <p class="muted none">Choose an endpoint to call it. Try it as somebody else, or as nobody.</p> }
    </section>`,
  styles: `
    :host { display: grid; grid-template-columns: minmax(270px, 340px) minmax(0, 1fr); height: 100%; }
    .routes { padding: 1.2rem 1rem 2rem 1.3rem; border-right: 1px solid var(--slate-6); }
    .routes h2 { margin: 1.2rem 0 .3rem; font-size: .9rem; }
    .routes button { display: flex; gap: .6rem; align-items: center; width: 100%; padding: .35rem .5rem; border: 0; border-radius: 6px; background: none; text-align: left; } .routes button:hover { background: var(--slate-7); } .routes button.on { background: var(--slate-6); }
    code { overflow-wrap: anywhere; font-size: .84rem; }
    b.get, b.post, b.patch, b.delete, b.put { width: 52px; flex: none; font: 700 .74rem var(--mono); color: #8cc4ea; } b.post { color: #f0a27f; } b.patch, b.put { color: var(--yellow); } b.delete { color: var(--bad); }
    .try { padding: 1.4rem 1.6rem 2rem; } form { display: grid; gap: .9rem; margin-top: .6rem; }
    .address { display: flex; align-items: center; gap: .6rem; } .address .box { flex: 1; min-width: 0; } .options { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: .8rem; }
    .try h2 { display: flex; align-items: baseline; gap: .7rem; margin: 1.5rem 0 .5rem; } .try h2 b { color: var(--good); } .bad, .try h2 b.bad { color: var(--bad); } .try h2 small { font-weight: 450; font-stretch: 100%; font-size: .85rem; }
    .head { color: var(--slate-3); } pre { margin: .5rem 0 0; padding: .9rem 1rem; max-height: 380px; border-radius: var(--r); background: #151d24; white-space: pre-wrap; overflow-wrap: anywhere; }
    .none { margin-top: 1.2rem; }
    @media (max-width: 860px) { :host { grid-template-columns: minmax(0, 1fr); height: auto; } .routes { border: 0; } }
  `,
})
export class ConsolePage {
  private readonly api = inject(Api);
  private readonly live = inject(Live);
  protected readonly ms = ms;
  protected readonly routes = signal<RouteRow[]>([]);
  protected readonly chosen = signal<RouteRow | null>(null);
  protected readonly busy = signal(false);
  protected readonly problem = signal('');
  protected readonly answer = signal<Answer | null>(null);
  protected readonly trace = signal<Trace | null>(null);
  protected path = ''; protected body = ''; protected who = 'naledi'; protected key = '';

  protected readonly groups = computed(() => {
    const groups = new Map<string, RouteRow[]>();
    for (const r of this.routes()) groups.set(r.service, [...(groups.get(r.service) ?? []), r]);
    return [...groups].map(([service, routes]) => ({ service, routes }));
  });

  constructor() { void this.api.get<RouteRow[]>('ops/routes').then(r => this.routes.set(r), e => this.problem.set(explain(e))); }

  protected clean(pattern: string) { return pattern.replace(/:\w+}/g, '}'); }

  protected choose(route: RouteRow) {
    const example = examples[`${route.method} ${route.pattern}`];
    this.chosen.set(route);
    this.answer.set(null); this.trace.set(null); this.problem.set('');
    this.path = example?.path ?? route.pattern.replace(/{(\w+):guid}/g, '00000000-0000-0000-0000-000000000000').replace(/{[^}]+}/g, '1');
    this.body = example?.body ? JSON.stringify(example.body, null, 2) : '{\n}';
    this.key = crypto.randomUUID();
  }

  protected async send() {
    const route = this.chosen();
    if (!route || this.busy()) return;
    this.busy.set(true); this.problem.set(''); this.trace.set(null);
    try {
      const headers: Record<string, string> = {};
      if (this.who) headers['Authorization'] = `Bearer ${(await this.api.post<{ token: string }>('identity/token', { userId: this.who })).token}`;
      const hasBody = route.method !== 'GET' && route.method !== 'DELETE';
      if (hasBody) headers['Content-Type'] = 'application/json';
      if (route.method === 'POST' && this.key) headers['Idempotency-Key'] = this.key;
      const start = performance.now();
      const response = await fetch(`/bank/${this.path.replace(/^\//, '')}`, { method: route.method, headers, body: hasBody ? this.body : undefined });
      const text = await response.text();
      this.answer.set({ status: response.status, text: pretty(text), ms: performance.now() - start, headers: [...response.headers].filter(([n]) => ['content-type', 'location', 'retry-after', 'www-authenticate'].includes(n)) });
      const id = response.headers.get('traceparent')?.split('-')[1];
      if (id) this.trace.set((await this.api.get<{ trace: Trace }>(`ops/traces/${id}`).catch(() => null))?.trace ?? null);
      if (hasBody || route.method === 'DELETE') void this.live.refresh();
    } catch (e) { this.problem.set(explain(e)); } finally { this.busy.set(false); }
  }
}
