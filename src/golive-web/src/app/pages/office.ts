import { Component, DestroyRef, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink, RouterLinkActive } from '@angular/router';
import { Api, explain } from '../core/api';
import { clock, count, day, money, ms, pretty } from '../core/format';
import { Live } from '../core/live';
import { Badge } from '../core/models';
import { PhoneState } from '../phone/state';
import { Icon } from '../ui/icon';

interface Desk { id: string; title: string; who: string; quests: string[] }
/** The internal applications, and the tickets that connect the bank to them. */
const desks: Desk[] = [
  { id: 'crm', title: 'CRM', who: 'Dynamics 365, used by the private bankers', quests: ['crm-profile', 'onboarding', 'messages'] },
  { id: 'kyc', title: 'KYC', who: 'Know your client: identity and sanctions checks', quests: ['onboarding'] },
  { id: 'aml', title: 'AML monitor', who: 'Financial crime analysts follow up what your rules find', quests: ['aml-rules'] },
  { id: 'payments', title: 'Payments hub', who: 'Every instruction on its way to another bank', quests: ['payments'] },
  { id: 'ledger', title: 'Ledger', who: 'The books of the bank', quests: ['sql-schema'] },
  { id: 'cards', title: 'Card management', who: 'What the card scheme believes about every card', quests: ['cards'] },
  { id: 'credit', title: 'Credit desk', who: 'Requests to the credit bureau', quests: ['loans'] },
  { id: 'treasury', title: 'Treasury', who: 'Exchange rates and share prices, moving all day', quests: ['forex', 'investments'] },
  { id: 'functions', title: 'Functions', who: 'Work that happens while nobody is watching', quests: ['functions'] },
];

/* eslint-disable @typescript-eslint/no-explicit-any */
@Component({
  selector: 'gl-office',
  imports: [RouterLink, RouterLinkActive, FormsModule, Icon],
  template: `
    <nav aria-label="Back office">
      <h1>Back office</h1>
      @for (d of desks; track d.id) { <a [routerLink]="['/office', d.id]" routerLinkActive="on">{{ d.title }}@if (!open(d)) { <gl-icon name="lock"/> } @else if (news()[d.id]) { <i title="Something happened here"></i> }</a> }
    </nav>
    <section class="scroll">
      @if (current(); as d) {
        <header><h2>{{ d.title }}</h2><p class="muted">{{ d.who }}</p></header>
        @if (!open(d)) {
          <div class="closed"><gl-icon name="lock"/><div><p>The banking app does not talk to this system yet.</p>@for (q of d.quests; track q) { <p>Connect it with <a [routerLink]="['/ticket', q]">{{ live.quest(q)?.title }}</a>, ticket {{ live.quest(q)?.number }}.</p> }</div></div>
        }
        @if (problem()) { <p class="bad" role="alert">{{ problem() }}</p> }
        @if (data() && loaded() === d.id) {
          @switch (d.id) {
            @case ('crm') {
              <h3>Cases</h3>
              @for (c of data().cases; track c.id) {
                <article [class.done]="c.resolved">
                  <div class="who"><b>{{ c.title }}</b><small>{{ c.customer ?? 'Unknown contact' }}, {{ c.ticketNumber }}, {{ day(c.createdOn) }} {{ clock(c.createdOn) }}</small></div>
                  <p>{{ c.description }}</p>
                  @if (c.reply) { <p class="reply">{{ c.reply }}</p> }
                  @else { <form (ngSubmit)="reply(c.id)"><input class="box" [name]="'r' + c.id" aria-label="Reply" placeholder="Good morning. I have…" [(ngModel)]="replies[c.id]"><button class="btn" [disabled]="busy() || !replies[c.id]">Send reply</button></form> }
                </article>
              } @empty { <p class="none">No cases. Send your banker a message from the app, and it turns up here.</p> }
              <h3>Contacts</h3>
              <table class="grid"><thead><tr><th>Name</th><th>Segment</th><th>Email</th><th>Mobile</th><th>Private banker</th></tr></thead><tbody>@for (c of data().contacts; track c.id) { <tr><td>{{ c.fullName }}</td><td>{{ c.segment }}</td><td>{{ c.email }}</td><td class="num">{{ c.mobile }}</td><td>{{ c.owner }}</td></tr> }</tbody></table>
            }
            @case ('kyc') {
              <table class="grid"><thead><tr><th>Applicant</th><th>ID number</th><th>Identity</th><th>Sanctions</th><th>Risk</th><th>Decision</th></tr></thead><tbody>
                @for (v of data(); track v.verificationId) { <tr><td>{{ v.fullName }}<small>{{ v.verificationId }}, {{ clock(v.at) }}</small></td><td class="num">{{ v.maskedId }}</td><td [class.bad]="v.identity !== 'Verified'">{{ v.identity }}</td><td [class.bad]="v.sanctions === 'Hit'">{{ v.sanctions }}@if (v.pep) { <small>Politically exposed</small> }</td><td>{{ v.risk }}</td>
                  <td>@if (v.decision) { {{ v.decision }} } @else { <button class="btn small" type="button" (click)="decide('kyc', v.verificationId, 'Approved')">Approve</button> <button class="btn small quiet" type="button" (click)="decide('kyc', v.verificationId, 'Declined')">Decline</button> }</td></tr> }
                @empty { <tr><td colspan="6" class="muted">Nobody has been screened. Open an account in the app, under You.</td></tr> }
              </tbody></table>
            }
            @case ('aml') {
              <p class="muted intro">Your rules raise the alerts. A person decides.</p>
              <table class="grid"><thead><tr><th>Client</th><th class="r">Amount</th><th>Rule</th><th>Reason</th><th class="r">Score</th><th>Decision</th></tr></thead><tbody>
                @for (a of data(); track a.alertId) { <tr><td>{{ a.client }}<small>{{ clock(a.at) }}</small></td><td class="r">{{ money(a.amount) }}</td><td><code>{{ a.ruleCode }}</code></td><td>{{ a.reason }}</td><td class="r"><b [class.bad]="a.score >= 70">{{ a.score }}</b></td>
                  <td>@if (a.status === 'Open') { <button class="btn small" type="button" (click)="decide('aml', a.alertId, 'Reported')">Report</button> <button class="btn small quiet" type="button" (click)="decide('aml', a.alertId, 'Cleared')">Clear</button> } @else { {{ a.status }} }</td></tr> }
                @empty { <tr><td colspan="6" class="muted">Quiet so far. Pay somebody R30 000 from the app, or wait for a client who does.</td></tr> }
              </tbody></table>
            }
            @case ('payments') {
              <table class="grid"><thead><tr><th>Instruction</th><th>To</th><th>Reference</th><th>Speed</th><th class="r">Amount</th><th>Status</th></tr></thead><tbody>
                @for (p of data(); track p.instructionId) { <tr><td class="num">{{ p.instructionId }}<small>{{ clock(p.at) }}</small></td><td>{{ p.creditorName }}<small class="num">{{ p.creditorAccount }}</small></td><td>{{ p.reference }}</td><td>{{ p.rail === 'instant' ? 'Instant' : 'Normal' }}</td><td class="r">{{ money(p.amount) }}</td><td>{{ p.status }}</td></tr> }
                @empty { <tr><td colspan="6" class="muted">No payments yet.</td></tr> }
              </tbody></table>
            }
            @case ('ledger') {
              <dl class="num">@for (t of data().totals; track t.kind) { <div><dt>{{ kindOf(t.kind) }}, {{ t.accounts }} accounts</dt><dd>{{ money(t.balance) }}</dd></div> }</dl>
              <h3>Latest of {{ count(data().transactions) }} transactions</h3>
              <table class="grid"><thead><tr><th>Posted</th><th>Client</th><th>Account</th><th>Description</th><th>Category</th><th class="r">Amount</th></tr></thead><tbody>@for (t of data().latest; track t.id) { <tr><td class="num">{{ clock(t.postedAt) }}</td><td>{{ t.client }}</td><td class="num">{{ t.account }}</td><td>{{ t.description }}</td><td>{{ t.category }}</td><td class="r">{{ money(t.amount) }}</td></tr> }</tbody></table>
            }
            @case ('cards') {
              <table class="grid"><thead><tr><th>Card</th><th>Client</th><th>Our database</th><th>Card scheme</th><th class="r">Daily limit</th></tr></thead><tbody>
                @for (c of data(); track c.id) { <tr><td>{{ c.nickname }}<small class="num">•••• {{ c.last4 }}, {{ c.kind }}</small></td><td>{{ c.client }}</td><td>{{ c.isFrozen ? 'Frozen' : 'Active' }}</td><td [class.bad]="c.scheme && (c.scheme.status === 'BLOCKED') !== c.isFrozen">{{ c.scheme ? (c.scheme.status === 'BLOCKED' ? 'Blocked' : 'Active') + ', ' + clock(c.scheme.updatedAt) : 'Never told otherwise' }}</td><td class="r">{{ money(c.dailyLimit) }}</td></tr> }
              </tbody></table>
            }
            @case ('credit') {
              <p class="muted intro">The bureau sees the ID number in the body of the request. We keep no copy here.</p>
              <table class="grid"><thead><tr><th>Time</th><th class="r">Answer</th><th class="r">Time taken</th></tr></thead><tbody>@for (c of data(); track $index) { <tr><td class="num">{{ clock(c.at) }}</td><td class="r" [class.bad]="c.status >= 400">{{ c.status }}</td><td class="r">{{ ms(c.ms) }}</td></tr> } @empty { <tr><td colspan="3" class="muted">Nobody asked for a loan yet.</td></tr> }</tbody></table>
            }
            @case ('treasury') {
              <h3>Exchange rates</h3><dl class="num">@for (r of pairs(data().rates); track r[0]) { <div><dt>{{ r[0].slice(0, 3) }} in rand</dt><dd>{{ r[1].toFixed(4) }}</dd></div> }</dl>
              <h3>Share prices</h3><dl class="num">@for (r of pairs(data().prices); track r[0]) { <div><dt>{{ r[0] }}</dt><dd>{{ money(r[1]) }}</dd></div> }</dl>
              <p class="muted intro">The bank asked Treasury for a rate {{ count(data().calls) }} times since it started.</p>
            }
            @case ('functions') {
              <table class="grid"><thead><tr><th>Function</th><th>Runs when</th><th></th></tr></thead><tbody>
                @for (f of data().functions; track f.name) { <tr><td><code>{{ f.name }}</code></td><td>{{ f.trigger === 'timer' ? 'The timer says so: ' + f.source : 'A message arrives on ' + f.source }}</td><td class="r">@if (f.trigger === 'timer') { <button class="btn small" type="button" [disabled]="busy()" (click)="run(f.name)">Run now</button> }</td></tr> }
                @empty { <tr><td colspan="3" class="muted">No functions have been deployed.</td></tr> }
              </tbody></table>
              <h3>Messages on the bus</h3>
              @for (m of data().messages; track $index) { <details><summary><code>{{ m.topic }}</code> <small>{{ clock(m.at) }}, {{ m.error ? 'failed' : m.deliveredTo.length ? 'handled by ' + m.deliveredTo.join(', ') : 'nobody listens' }}</small></summary><pre>{{ m.error || pretty(m.json) }}</pre></details> }
              @empty { <p class="none">No messages yet. Tap a card in the app.</p> }
            }
          }
        }
      }
    </section>`,
  styles: `
    :host { display: grid; grid-template-columns: 190px minmax(0, 1fr); height: 100%; }
    nav { padding: 1.2rem .7rem; border-right: 1px solid var(--slate-6); } nav h1 { font-size: 1.15rem; padding: 0 .6rem .8rem; }
    nav a { display: flex; align-items: center; justify-content: space-between; padding: .5rem .6rem; border-radius: 6px; color: var(--slate-3); text-decoration: none; font-weight: 550; } nav a:hover { background: var(--slate-7); } nav a.on { background: var(--slate-6); color: var(--mist); } nav i { width: 8px; height: 8px; border-radius: 50%; background: var(--rufous); }
    section { padding: 1.3rem 1.5rem 2.5rem; } header { margin-bottom: 1.2rem; } h2 { font-size: 1.6rem; } h3 { margin: 1.6rem 0 .6rem; } h3:first-of-type { margin-top: .4rem; } .grid + h3:first-of-type, .scroll + h3:first-of-type { margin-top: 1.6rem; }
    .closed { display: flex; gap: 1rem; margin-bottom: 1.4rem; padding: 1rem 1.2rem; border-radius: 10px; background: var(--slate-7); } .closed gl-icon { font-size: 1.3rem; color: var(--yellow); }
    td small { display: block; color: var(--slate-3); } .bad { color: var(--bad); font-weight: 600; } .intro { margin: .4rem 0 1rem; } .none { color: var(--slate-3); }
    article { margin-bottom: .6rem; padding: .9rem 1.1rem; border-radius: 9px; background: var(--slate-7); } article.done { background: var(--slate-8); } .who { display: flex; flex-wrap: wrap; justify-content: space-between; gap: .2rem 1rem; } .who small { color: var(--slate-3); } article p { margin-top: .4rem; } article form { display: flex; gap: .5rem; margin-top: .8rem; } .reply { padding-left: .9rem; border-left: 3px solid var(--good); color: #c8d5de; }
    dl { display: grid; grid-template-columns: repeat(auto-fit, minmax(170px, 1fr)); gap: 2px; margin: 0; } dl div { padding: .8rem 1rem; background: var(--slate-7); } dt { color: var(--slate-3); font-size: .84rem; } dd { margin: 0; font-size: 1.15rem; font-weight: 680; }
    details { border-bottom: 1px solid var(--slate-7); } summary { padding: .5rem 0; cursor: pointer; } summary small { color: var(--slate-3); } pre { margin: 0 0 .7rem; padding: .7rem 1rem; border-radius: var(--r); background: #151d24; overflow: auto; }
    @media (max-width: 860px) { :host { grid-template-columns: minmax(0, 1fr); height: auto; } nav { display: flex; flex-wrap: wrap; border: 0; } nav h1 { width: 100%; } nav a { gap: .4rem; } section { overflow-x: auto; } }
  `,
})
export class OfficePage {
  readonly desk = input.required<string>();
  protected readonly live = inject(Live);
  private readonly api = inject(Api);
  private readonly phone = inject(PhoneState);
  protected readonly desks = desks;
  protected readonly clock = clock; protected readonly count = count; protected readonly day = day; protected readonly money = money; protected readonly ms = ms; protected readonly pretty = pretty;

  protected readonly current = computed(() => desks.find(d => d.id === this.desk()));
  // Every desk has its own shape, and each is used in one place only: its part of the template.
  protected readonly data = signal<any>(null);
  protected readonly loaded = signal('');
  protected readonly problem = signal('');
  protected readonly busy = signal(false);
  protected readonly news = signal<Record<string, boolean>>({});
  protected replies: Record<string, string> = {};

  constructor() {
    effect(() => { this.desk(); untracked(() => { this.news.update(n => ({ ...n, [this.desk()]: false })); void this.load(); }); });
    const timer = setInterval(() => void this.load(), 3000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
    const names: Record<string, string> = { crm: 'crm', kyc: 'kyc', aml: 'aml', 'payments-hub': 'payments', 'card-management': 'cards', treasury: 'treasury', 'credit-bureau': 'credit' };
    effect(() => { const events = this.live.heartbeat()?.events ?? []; untracked(() => { for (const e of events) { const desk = names[e.system]; if (desk && desk !== this.desk()) this.news.update(n => ({ ...n, [desk]: true })); } }); });
  }

  protected open(desk: Desk) { return desk.quests.some(q => this.live.quest(q)?.shipped); }
  protected pairs(values: Record<string, number>) { return Object.entries(values); }
  protected kindOf(kind: string) { return kind.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase().replace(/^./, c => c.toUpperCase()); }

  protected async load() {
    const desk = this.desk();
    if (!desks.some(d => d.id === desk)) return;
    try {
      const data = await this.api.get(`office/${desk}`);
      if (desk === this.desk()) { this.data.set(data); this.loaded.set(desk); this.problem.set(''); }
    } catch (e) { if (desk === this.desk()) this.problem.set(explain(e)); }
  }

  private async act(work: () => Promise<{ badge?: Badge | null } | void>) {
    this.busy.set(true);
    try { this.live.badge((await work())?.badge); await this.load(); this.phone.refresh(); } catch (e) { this.live.toast('That did not work', explain(e), 'problem'); } finally { this.busy.set(false); }
  }

  protected reply(id: string) { void this.act(async () => { const answer = await this.api.post<{ badge: Badge | null }>(`office/crm/cases/${id}/reply`, { reply: this.replies[id], resolve: true }); delete this.replies[id]; return answer; }); }
  protected decide(desk: string, id: string, decision: string) { void this.act(() => this.api.post(`office/${desk}/${id}/decision`, { decision })); }
  protected run(name: string) { void this.act(async () => { const { posted } = await this.api.post<{ posted: number }>(`office/functions/${name}/run`); this.live.toast(`${name} ran`, posted ? `It paid interest on ${posted} accounts.` : 'It had nothing left to do today, which is what running twice should do.'); }); }
}
