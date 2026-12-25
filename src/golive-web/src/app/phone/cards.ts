import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Bank } from '../core/bank';
import { count, day, money } from '../core/format';
import { Action, BankCard, PhoneState, remote } from './state';

@Component({
  selector: 'gl-phone-cards',
  imports: [FormsModule],
  template: `
    @if (cards.error()) { <p class="oops" role="alert">{{ cards.error() }}</p> }
    @for (card of cards.value(); track card.id) {
      <article>
        <div class="plastic" [class.frozen]="card.isFrozen" [class.virtual]="card.kind === 'Virtual'">
          <b>{{ card.nickname }}</b><span>•••• {{ card.last4 }}</span><small>{{ card.isFrozen ? 'Frozen' : card.kind }}</small>
        </div>
        <label>Daily limit, {{ money(limits[card.id] ?? card.dailyLimit) }}
          <input type="range" min="0" max="50000" step="500" [ngModel]="limits[card.id] ?? card.dailyLimit" (ngModelChange)="limits[card.id] = $event" (change)="save(card, { dailyLimit: limits[card.id] })">
        </label>
        <button class="cta" [class.soft]="!card.isFrozen" type="button" [disabled]="action.busy()" (click)="save(card, { isFrozen: !card.isFrozen })">{{ card.isFrozen ? 'Unfreeze' : 'Freeze this card' }}</button>
      </article>
    } @empty { @if (cards.busy()) { <p class="wait">Loading your cards…</p> } }
    @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
  `,
  styles: `
    article { display: grid; gap: .7rem; margin-bottom: 1.4rem; }
    .plastic { display: grid; grid-template-columns: 1fr auto; align-content: space-between; height: 168px; padding: 1.1rem 1.2rem; border-radius: 16px; color: #fff; background: #25303b; transition: filter .3s, opacity .3s; position: relative; overflow: hidden; }
    .plastic::after { content: ''; position: absolute; inset: 0 0 0 55%; background: radial-gradient(ellipse 8px 3.500px at 50% 50%, #b4481f 98%, transparent) 0 0 / 32px 20px; opacity: .8; mask: linear-gradient(90deg, transparent, #000); }
    .plastic > * { position: relative; z-index: 1; }
    .plastic b { grid-column: span 2; font-size: 1.05rem; }
    .plastic.virtual { background: #4b6072; }
    .plastic span { font-family: var(--mono); font-size: 1rem; }
    .plastic small { align-self: center; padding: .1rem .45rem; border-radius: 5px; background: rgb(0 0 0 / .35); }
    .plastic.frozen { filter: grayscale(1) brightness(1.5); }
  `,
})
export class PhoneCards {
  private readonly bank = inject(Bank);
  protected readonly money = money;
  protected readonly action = new Action();
  protected readonly cards = remote(() => this.bank.get<BankCard[]>('cards'));
  protected limits: Record<number, number> = {};

  protected save(card: BankCard, change: { isFrozen?: boolean; dailyLimit?: number }) {
    void this.action.run(async () => { try { await this.bank.patch(`cards/${card.id}`, change); } finally { delete this.limits[card.id]; await this.cards.reload(); } });
  }
}

interface Shop { name: string; mcc: string; amount: number; currency?: string; country?: string; place: string }
interface Tap { approved: boolean; reason: string; saved: number; balance: number }

@Component({
  selector: 'gl-phone-tap',
  imports: [FormsModule],
  template: `
    <p class="hint">Your card program decides about every tap. Go shopping, and see what it says.</p>
    <label class="travel"><input type="checkbox" [(ngModel)]="travel"> Travel mode</label>
    <div class="sheet">
      @for (shop of shops; track shop.name) {
        <button class="line" type="button" [disabled]="action.busy()" (click)="tap(shop)"><span>{{ shop.name }}<small>{{ shop.place }}</small></span><b>{{ money(shop.amount) }}</b></button>
      }
    </div>
    @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
    @if (last(); as t) {
      <div class="till" [class.no]="!t.approved" role="status">
        <b>{{ t.approved ? 'Approved' : 'Declined' }}</b><span>{{ t.shop }}{{ t.approved ? '' : ': ' + t.reason }}</span>
        @if (t.saved > 0) { <span>{{ money(t.saved) }} rounded up into your savings</span> }
      </div>
    }
  `,
  styles: `
    .travel { display: flex; align-items: center; gap: .6rem; margin: .8rem 0; font-size: .9rem; color: var(--text); min-height: 40px; }
    .travel input { width: 20px; height: 20px; accent-color: var(--accent); }
    .till { display: grid; gap: .2rem; margin-top: 1rem; padding: 1rem; border-radius: 14px; background: #17724c; color: #fff; }
    .till b { font-size: 1.15rem; }
    .till.no { background: #8f2b14; }
  `,
})
export class PhoneTap {
  private readonly bank = inject(Bank);
  private readonly phone = inject(PhoneState);
  protected readonly money = money;
  protected readonly action = new Action();
  protected readonly last = signal<(Tap & { shop: string }) | null>(null);
  protected travel = false;
  protected readonly shops: Shop[] = [
    { name: 'Truth Coffee', mcc: '5814', amount: 42.5, place: 'Cape Town' },
    { name: 'Woolworths Food', mcc: '5411', amount: 684.35, place: 'Gardens' },
    { name: 'Engen, N2', mcc: '5541', amount: 950, place: 'Somerset West' },
    { name: 'GrandWest Casino', mcc: '7995', amount: 500, place: 'Goodwood' },
    { name: 'Hôtel du Nord', mcc: '7011', amount: 3120, country: 'FR', currency: 'EUR', place: 'Paris, France' },
    { name: 'Diamond Works', mcc: '5944', amount: 48000, place: 'Foreshore' },
  ];

  protected tap(shop: Shop) {
    void this.action.run(async () => {
      const answer = await this.bank.post<Tap>('cards/1/tap', { merchant: shop.name, mcc: shop.mcc, amount: shop.amount, currency: shop.currency, countryCode: shop.country, travelMode: this.travel });
      this.last.set({ ...answer, shop: shop.name });
      this.phone.refresh();
    });
  }
}

@Component({
  selector: 'gl-phone-rewards',
  template: `
    @if (rewards.value(); as r) {
      <p class="big">{{ count(r.points) }} points</p>
      <p class="hint">One point for every full R10 you spend on a card. Your functions app adds them, a moment after each tap.</p>
      <h3>Latest</h3>
      <div class="sheet">
        @for (item of r.recent; track $index) { <div class="line"><span>{{ item.reason }}<small>{{ day(item.earnedAt) }}</small></span><b class="plus">+{{ item.points }}</b></div> }
        @empty { <p class="wait">No points yet. Tap your card somewhere.</p> }
      </div>
    } @else { <p [class]="rewards.error() ? 'oops' : 'wait'">{{ rewards.error() || 'Loading…' }}</p> }
  `,
})
export class PhoneRewards {
  private readonly bank = inject(Bank);
  protected readonly count = count;
  protected readonly day = day;
  protected readonly rewards = remote(() => this.bank.get<{ points: number; recent: { points: number; reason: string; earnedAt: string }[] }>('rewards'));
}
