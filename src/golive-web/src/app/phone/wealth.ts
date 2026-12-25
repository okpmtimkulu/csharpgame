import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Bank } from '../core/bank';
import { count, money } from '../core/format';
import { Action, PhoneState, remote } from './state';

interface Holding { symbol: string; name: string; units: number; price: number | null; value: number | null; gain: number | null; available: boolean }

@Component({
  selector: 'gl-phone-investments',
  template: `
    @if (portfolio.value(); as p) {
      <p class="big">{{ money(p.totalValue) }}</p>
      <p class="hint">{{ p.gain >= 0 ? 'Up' : 'Down' }} {{ money(gap(p.gain)) }} on what you paid</p>
      <h3>Holdings</h3>
      <div class="sheet">
        @for (h of p.holdings; track h.symbol) {
          <div class="line">
            <span>{{ h.name }}<small>{{ count(h.units) }} units{{ h.price ? ' at ' + money(h.price) : '' }}</small></span>
            @if (h.available) { <b>{{ money(h.value ?? 0) }}<small [class.plus]="(h.gain ?? 0) > 0">{{ (h.gain ?? 0) > 0 ? '+' : '' }}{{ money(h.gain ?? 0) }}</small></b> }
            @else { <b><small>No price right now</small></b> }
          </div>
        }
      </div>
    } @else { <p [class]="portfolio.error() ? 'oops' : 'wait'">{{ portfolio.error() || 'Fetching six prices…' }}</p> }
  `,
  styles: `b { text-align: right; } .line small.plus { color: #17724c; }`,
})
export class PhoneInvestments {
  private readonly bank = inject(Bank);
  protected readonly money = money;
  protected readonly count = count;
  protected readonly gap = Math.abs;
  protected readonly portfolio = remote(() => this.bank.get<{ totalValue: number; totalCost: number; gain: number; holdings: Holding[] }>('investments'));
}

@Component({
  selector: 'gl-phone-forex',
  imports: [FormsModule],
  template: `
    <form (ngSubmit)="quote()">
      <div class="segments" role="group" aria-label="Currency">@for (c of ['USD', 'EUR', 'GBP']; track c) { <button type="button" [attr.aria-pressed]="currency() === c" (click)="currency.set(c)">{{ c }}</button> }</div>
      <label>Rand to spend <input name="rand" type="number" inputmode="decimal" [(ngModel)]="rand"></label>
      <button class="cta" [class.soft]="!!live()" [disabled]="action.busy() || !rand">{{ live() ? 'New quote' : 'Get a quote' }}</button>
    </form>
    @if (deal(); as q) {
      <div class="deal" [class.late]="!live()">
        <small>You get</small><p class="big">{{ q.currency }} {{ two(q.foreignAmount) }}</p><small>at R {{ q.rate.toFixed(4) }}</small>
        <div class="time" role="timer" [attr.aria-label]="left() + ' seconds left'"><i [style.width.%]="left() / 60 * 100"></i></div>
        <small>{{ live() ? 'This price holds for ' + left() + ' seconds' : 'This price has expired' }}</small>
        <button class="cta" type="button" [disabled]="action.busy()" (click)="accept()">{{ live() ? 'Buy' : 'Try it anyway' }}</button>
      </div>
    }
    @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
    @if (action.done()) { <p class="yes" role="status">{{ action.done() }}</p> }
  `,
  styles: `
    .deal { display: grid; gap: .35rem; margin: 1.1rem 0; padding: 1.1rem; border-radius: 16px; background: #fff; }
    .deal small { color: var(--soft); }
    .time { height: 6px; border-radius: 3px; background: #dfe7ec; overflow: hidden; }
    .time i { display: block; height: 100%; background: var(--accent); transition: width 1s linear; }
    .late .big { opacity: .45; text-decoration: line-through; }
    .oops, .yes { margin-top: .8rem; }
  `,
})
export class PhoneForex {
  private readonly bank = inject(Bank);
  private readonly phone = inject(PhoneState);
  protected readonly action = new Action();
  protected readonly currency = signal('USD');
  protected readonly deal = signal<{ quoteId: string; currency: string; rate: number; foreignAmount: number; expiresAt: string } | null>(null);
  protected readonly now = signal(Date.now());
  protected readonly left = computed(() => { const q = this.deal(); return q ? Math.max(0, Math.min(60, Math.round((Date.parse(q.expiresAt) - this.now()) / 1000))) : 0; });
  protected readonly live = computed(() => !!this.deal() && this.left() > 0);
  protected rand: number | null = 5000;

  constructor() {
    const timer = setInterval(() => this.now.set(Date.now()), 1000);
    inject(DestroyRef).onDestroy(() => clearInterval(timer));
  }

  protected two(value: number) { return value.toLocaleString('en-ZA', { minimumFractionDigits: 2, maximumFractionDigits: 2 }); }
  protected quote() { void this.action.run(async () => { this.deal.set(await this.bank.post('fx/quotes', { currency: this.currency(), randAmount: this.rand })); this.now.set(Date.now()); }); }
  protected accept() {
    const q = this.deal();
    if (!q) return;
    void this.action.run(async () => { await this.bank.post(`fx/quotes/${q.quoteId}/accept`); this.phone.refresh(); this.deal.set(null); return `You bought ${q.currency} ${this.two(q.foreignAmount)}.`; });
  }
}

@Component({
  selector: 'gl-phone-loans',
  imports: [FormsModule],
  template: `
    <form (ngSubmit)="ask()">
      <label>Amount, {{ money(amount) }} <input name="amount" type="range" min="5000" max="500000" step="5000" [(ngModel)]="amount"></label>
      <label>Over {{ term }} months <input name="term" type="range" min="6" max="72" step="6" [(ngModel)]="term"></label>
      <label>Net income a month <input name="income" type="number" inputmode="decimal" [(ngModel)]="income"></label>
      <button class="cta" [disabled]="action.busy()">{{ action.busy() ? 'Asking the credit bureau…' : 'Can I afford it?' }}</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
    </form>
    @if (answer(); as a) {
      <div class="offer" role="status">
        @if (a.decision === 'Declined') { <b>Not this time</b><p class="hint">The reason: {{ a.reason }}</p> }
        @else { <small>Every month</small><p class="big">{{ money(a.instalment) }}</p><p class="hint">at {{ a.rate }}% a year, {{ money(a.totalRepayable) }} in total</p> }
      </div>
    }
  `,
  styles: `.offer { margin-top: 1rem; padding: 1.1rem; border-radius: 16px; background: #fff; } .offer small { color: var(--soft); }`,
})
export class PhoneLoans {
  private readonly bank = inject(Bank);
  protected readonly money = money;
  protected readonly action = new Action();
  protected readonly answer = signal<{ decision: string; reason: string | null; rate: number; instalment: number; totalRepayable: number } | null>(null);
  protected amount = 120000;
  protected term = 36;
  protected income: number | null = 65000;

  protected ask() { void this.action.run(async () => { this.answer.set(null); this.answer.set(await this.bank.post('loans/quote', { amount: this.amount, termMonths: this.term, netIncome: this.income })); }); }
}

@Component({
  selector: 'gl-phone-insights',
  template: `
    @if (insights.value(); as i) {
      <p class="big">{{ money(i.totalSpent) }}</p>
      <p class="hint">spent in the last {{ i.days }} days</p>
      <ul>
        @for (c of i.categories; track c.category) {
          <li [title]="c.count + ' transactions'"><span>{{ c.category }}</span><b>{{ money(c.spent) }}</b><i [style.width.%]="c.spent / i.categories[0].spent * 100"></i></li>
        }
      </ul>
    } @else { <p [class]="insights.error() ? 'oops' : 'wait'">{{ insights.error() || 'Adding it all up…' }}</p> }
  `,
  styles: `
    ul { display: grid; gap: .85rem; margin-top: 1.2rem; }
    li { display: grid; grid-template-columns: 1fr auto; gap: .3rem .5rem; font-size: .85rem; }
    b { font-variant-numeric: tabular-nums; font-weight: 600; }
    i { grid-column: span 2; height: 9px; min-width: 3px; border-radius: 0 4px 4px 0; background: #a5411b; }
  `,
})
export class PhoneInsights {
  private readonly bank = inject(Bank);
  protected readonly money = money;
  protected readonly insights = remote(() => this.bank.get<{ days: number; totalSpent: number; categories: { category: string; spent: number; count: number }[] }>('insights?days=30'));
}
