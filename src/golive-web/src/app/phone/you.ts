import { Component, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Bank } from '../core/bank';
import { day, money } from '../core/format';
import { Account, Action, remote } from './state';

@Component({
  selector: 'gl-phone-profile',
  template: `
    @if (profile.value(); as p) {
      <p class="big">{{ p.fullName }}</p><p class="hint">{{ p.segment }}</p>
      <h3>How we reach you</h3>
      <div class="sheet"><div class="line"><span>{{ p.email }}</span></div><div class="line"><span>{{ p.mobile }}</span></div></div>
      <h3>Your private banker</h3>
      <div class="sheet"><div class="line"><span>{{ p.banker.name }}<small>{{ p.banker.email }}</small><small>{{ p.banker.phone }}</small></span></div></div>
    } @else { <p [class]="profile.error() ? 'oops' : 'wait'">{{ profile.error() || 'Asking Dynamics 365…' }}</p> }
  `,
})
export class PhoneProfile {
  private readonly bank = inject(Bank);
  protected readonly profile = remote(() => this.bank.get<{ fullName: string; email: string; mobile: string; segment: string; banker: { name: string; email: string; phone: string } }>('profile'));
}

@Component({
  selector: 'gl-phone-messages',
  imports: [FormsModule],
  template: `
    <form (ngSubmit)="send()">
      <label>Subject <input name="subject" [(ngModel)]="subject"></label>
      <label>Message <textarea name="body" rows="3" [(ngModel)]="body"></textarea></label>
      <button class="cta" [disabled]="action.busy() || !subject || !body">{{ action.busy() ? 'Sending…' : 'Send to your banker' }}</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
      @if (action.done()) { <p class="yes" role="status">{{ action.done() }}</p> }
    </form>
    <h3>Conversation</h3>
    @for (m of messages.value(); track m.id) {
      <div class="talk"><b>{{ m.subject }}</b><p>{{ m.body }}</p>@if (m.reply) { <p class="reply">{{ m.reply }}</p> } @else { <small>{{ day(m.createdAt) }}, waiting for an answer</small> }</div>
    } @empty { <p class="wait">{{ messages.error() || (messages.busy() ? 'Loading…' : 'No messages yet.') }}</p> }
  `,
  styles: `
    .talk { display: grid; gap: .4rem; margin-bottom: .7rem; padding: .85rem 1rem; border-radius: 14px; background: #fff; }
    .talk small { color: var(--soft); }
    .reply { margin-left: 1rem; padding: .6rem .8rem; border-radius: 11px; background: #25303b; color: #fff; }
  `,
})
export class PhoneMessages {
  private readonly bank = inject(Bank);
  protected readonly day = day;
  protected readonly action = new Action();
  protected readonly messages = remote(() => this.bank.get<{ id: string; subject: string; body: string; reply: string | null; createdAt: string }[]>('messages'));
  protected subject = 'A bigger limit for December';
  protected body = 'We are travelling. Could you raise the limit on my travel card for two weeks?';

  protected send() {
    void this.action.run(async () => { await this.bank.post('messages', { subject: this.subject, body: this.body }); this.subject = this.body = ''; await this.messages.reload(); return 'Sent. Answer it yourself in the CRM, in the back office.'; });
  }
}

type Line = Record<string, unknown>;

@Component({
  selector: 'gl-phone-statements',
  imports: [FormsModule],
  template: `
    <div class="stack">
      <label>Account <select [(ngModel)]="account" (ngModelChange)="lines.reload()">@for (a of accounts.value(); track a.id) { <option [ngValue]="a.id">{{ a.name }}</option> }</select></label>
      <label>Month <select [(ngModel)]="month" (ngModelChange)="lines.reload()">@for (m of months; track m.id) { <option [ngValue]="m.id">{{ m.name }}</option> }</select></label>
    </div>
    <p class="hint">Straight from your query.</p>
    <div class="sheet">
      @for (l of lines.value(); track $index) {
        <div class="line"><span>{{ l['description'] }}<small>{{ date(l['postedAt']) }}</small></span><b [class.plus]="l['moneyIn'] != null">{{ l['moneyIn'] != null ? show(l['moneyIn']) : '−' + show(l['moneyOut']) }}<small>{{ show(l['runningTotal']) }}</small></b></div>
      } @empty { <p class="wait">{{ lines.error() || (lines.busy() ? 'Loading…' : 'Nothing happened in this month.') }}</p> }
    </div>
  `,
  styles: `b { text-align: right; } .hint { margin: .8rem 0 .5rem; }`,
})
export class PhoneStatements {
  private readonly bank = inject(Bank);
  protected account = 1;
  protected readonly months = [0, 1, 2].map(back => { const d = new Date(); d.setDate(1); d.setMonth(d.getMonth() - back); return { id: `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}`, name: d.toLocaleDateString('en-ZA', { month: 'long', year: 'numeric' }) }; });
  protected month = this.months[0].id;
  protected readonly accounts = remote(() => this.bank.get<Account[]>('accounts'));
  protected readonly lines = remote(() => this.bank.get<Line[]>(`statements/${this.account}?month=${this.month}`));
  protected date(value: unknown) { return typeof value === 'string' ? day(value) : ''; }
  protected show(value: unknown) { return typeof value === 'number' ? money(value) : ''; }
}

@Component({
  selector: 'gl-phone-callback',
  imports: [FormsModule],
  template: `
    <p class="hint">Something private to discuss? Your banker phones you.</p>
    <form (ngSubmit)="ask()">
      <label>ID number <input name="id" inputmode="numeric" [(ngModel)]="idNumber"></label>
      <label>Phone <input name="phone" inputmode="tel" [(ngModel)]="phone"></label>
      <label>About <select name="topic" [(ngModel)]="topic">@for (t of ['Lost card', 'Home loan', 'Something else']; track t) { <option>{{ t }}</option> }</select></label>
      <button class="cta" [disabled]="action.busy()">Call me</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
      @if (action.done()) { <p class="yes" role="status">{{ action.done() }}</p> }
    </form>
  `,
  styles: `.hint { margin-bottom: .9rem; }`,
})
export class PhoneCallback {
  private readonly bank = inject(Bank);
  protected readonly action = new Action();
  protected idNumber = southAfricanId(1988, 4, 12, 5047);
  protected phone = '+27 82 555 0110';
  protected topic = 'Lost card';
  protected ask() { void this.action.run(async () => `We will call you. Your reference is ${(await this.bank.post<{ reference: string }>('support/callback', { idNumber: this.idNumber, phone: this.phone, topic: this.topic })).reference}.`); }
}

/** Date of birth, a sequence number, citizenship, and a Luhn check digit. */
export function southAfricanId(year: number, month: number, dayOfMonth: number, sequence: number): string {
  const body = `${String(year % 100).padStart(2, '0')}${String(month).padStart(2, '0')}${String(dayOfMonth).padStart(2, '0')}${String(sequence).padStart(4, '0')}08`;
  const sum = [...body].reverse().reduce((total, c, i) => { const n = Number(c) * (i % 2 === 0 ? 2 : 1); return total + (n > 9 ? n - 9 : n); }, 0);
  return body + ((10 - (sum % 10)) % 10);
}

@Component({
  selector: 'gl-phone-onboarding',
  imports: [FormsModule],
  template: `
    <p class="hint">Welcome to Kestrel. It takes three minutes. These people would like an account:</p>
    <div class="people">@for (p of people; track p.name) { <button type="button" (click)="pick(p)">{{ p.name }}<small>{{ p.who }}</small></button> }</div>
    <form (ngSubmit)="apply()">
      <label>Full name <input name="name" [(ngModel)]="name"></label>
      <label>ID number <input name="id" inputmode="numeric" [(ngModel)]="idNumber"></label>
      <label>Email <input name="email" type="email" [(ngModel)]="email"></label>
      <button class="cta" [disabled]="action.busy()">{{ action.busy() ? 'Checking…' : 'Open my account' }}</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
    </form>
    @if (answer(); as a) {
      <div class="yes" role="status">
        @switch (a.status) {
          @case ('Approved') { Welcome! Your account number is <b>{{ a.accountNumber }}</b>. }
          @case ('Referred') { Thank you. One of our bankers will phone you. }
          @default { We cannot open an account for you at the moment. }
        }
      </div>
    }
  `,
  styles: `
    .people { display: grid; grid-template-columns: 1fr 1fr; gap: .5rem; margin: .8rem 0 1.1rem; }
    .people button { padding: .6rem .75rem; border: 1px solid #b9c6cf; border-radius: 11px; background: #fff; color: inherit; text-align: left; font-weight: 600; font-size: .8rem; }
    .people small { display: block; font-weight: 450; color: var(--soft); }
    .yes { margin-top: 1rem; }
  `,
})
export class PhoneOnboarding {
  private readonly bank = inject(Bank);
  protected readonly action = new Action();
  protected readonly answer = signal<{ status: string; accountNumber?: string } | null>(null);
  protected readonly people = [
    { name: 'Amahle Zulu', who: 'architect' }, { name: 'Jonas Botha', who: 'winemaker' },
    { name: 'Hon. Lerato Khoza', who: 'member of parliament' }, { name: 'Viktor Phantom', who: 'says he imports pianos' },
  ];
  protected name = '';
  protected idNumber = '';
  protected email = '';

  constructor() { this.pick(this.people[0]); }

  protected pick(person: { name: string }) {
    this.answer.set(null);
    this.name = person.name;
    this.idNumber = southAfricanId(1970 + Math.floor(Math.random() * 30), 1 + Math.floor(Math.random() * 12), 1 + Math.floor(Math.random() * 28), 5000 + Math.floor(Math.random() * 4999));
    this.email = `${person.name.toLowerCase().replace(/[^a-z]+/g, '.')}@example.com`;
  }
  protected apply() { void this.action.run(async () => { this.answer.set(null); this.answer.set(await this.bank.post('onboarding', { fullName: this.name, idNumber: this.idNumber, email: this.email })); }); }
}
