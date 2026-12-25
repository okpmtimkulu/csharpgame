import { Component, computed, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Bank } from '../core/bank';
import { day, money } from '../core/format';
import { Account, Action, Approval, Beneficiary, Payment, PhoneState, Transaction, remote } from './state';
import { chosenAccount } from './home';

const readable = (status: string) => status.replace(/([a-z])([A-Z])/g, '$1 $2').toLowerCase().replace(/^./, c => c.toUpperCase());

/** Transactions, with search and paging. */
@Component({
  selector: 'gl-phone-transactions',
  imports: [FormsModule],
  template: `
    <div class="stack">
      <label>Account
        <select [ngModel]="account()" (ngModelChange)="account.set($event); search.set(''); restart()">
          @for (a of accounts.value(); track a.id) { <option [ngValue]="a.id">{{ a.name }}, {{ money(a.balance) }}</option> }
        </select>
      </label>
      <label>Search <input type="search" placeholder="Truth Coffee" [ngModel]="search()" (ngModelChange)="search.set($event); restart()"></label>
    </div>
    @if (page.error()) { <p class="oops" role="alert">{{ page.error() }}</p> }
    @if (page.value(); as p) {
      <h3>{{ p.total }} {{ p.total === 1 ? 'transaction' : 'transactions' }}</h3>
      <div class="sheet">
        @for (t of p.items; track t.id) {
          <div class="line"><span>{{ t.description }}<small>{{ day(t.postedAt) }}, {{ t.category }}</small></span><b [class.plus]="t.amount > 0">{{ money(t.amount) }}</b></div>
        } @empty { <p class="wait">Nothing matches your search.</p> }
      </div>
      @if (p.items.length < p.total) { <button class="cta soft more" type="button" (click)="size.set(size() + 20); page.reload()">Show more</button> }
    }
  `,
  styles: `.more { width: 100%; margin-top: .8rem; }`,
})
export class PhoneTransactions {
  private readonly bank = inject(Bank);
  protected readonly money = money;
  protected readonly day = day;
  protected readonly account = chosenAccount;
  protected readonly search = signal('');
  protected readonly size = signal(20);
  protected readonly accounts = remote(() => this.bank.get<Account[]>('accounts'));
  protected readonly page = remote(() => this.bank.get<{ items: Transaction[]; total: number }>(`accounts/${this.account()}/transactions?pageSize=${Math.min(this.size(), 100)}&search=${encodeURIComponent(this.search())}`));

  protected restart() { this.size.set(20); void this.page.reload(); }
}

@Component({
  selector: 'gl-phone-transfer',
  imports: [FormsModule],
  template: `
    <form (ngSubmit)="move()">
      <label>From <select name="from" [(ngModel)]="from">@for (a of accounts.value(); track a.id) { <option [ngValue]="a.id">{{ a.name }}, {{ money(a.available) }}</option> }</select></label>
      <label>To <select name="to" [(ngModel)]="to">@for (a of accounts.value(); track a.id) { <option [ngValue]="a.id">{{ a.name }}</option> }</select></label>
      <label>Amount in rand <input name="amount" type="number" inputmode="decimal" step="0.01" [(ngModel)]="amount"></label>
      <label>Reference <input name="reference" maxlength="20" [(ngModel)]="reference"></label>
      <button class="cta" [disabled]="action.busy() || !amount">{{ action.busy() ? 'Moving…' : 'Transfer' }}</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
      @if (action.done()) { <p class="yes" role="status">{{ action.done() }}</p> }
    </form>
  `,
})
export class PhoneTransfer {
  private readonly bank = inject(Bank);
  private readonly phone = inject(PhoneState);
  protected readonly money = money;
  protected readonly action = new Action();
  protected readonly accounts = remote(() => this.bank.get<Account[]>('accounts'));
  protected from = 1;
  protected to = 2;
  protected amount: number | null = 500;
  protected reference = 'Rainy day';

  protected move() {
    void this.action.run(async () => {
      const r = await this.bank.post<{ amount: number; fromBalance: number }>('transfers', { fromAccountId: this.from, toAccountId: this.to, amount: this.amount, reference: this.reference });
      this.phone.refresh();
      return `${money(r.amount)} moved. ${money(r.fromBalance)} left.`;
    });
  }
}

@Component({
  selector: 'gl-phone-beneficiaries',
  imports: [FormsModule],
  template: `
    <div class="sheet">
      @for (b of people.value(); track b.id) {
        <div class="line"><span>{{ b.name }}<small>{{ b.bankName }}, {{ b.accountNumber }}</small></span><button type="button" (click)="remove(b)">Remove</button></div>
      } @empty { <p class="wait">{{ people.error() || (people.busy() ? 'Loading…' : 'Nobody saved yet.') }}</p> }
    </div>
    <h3>Someone new</h3>
    <form (ngSubmit)="add()">
      <label>Name <input name="name" [(ngModel)]="name"></label>
      <label>Bank <select name="bank" [(ngModel)]="bankName">@for (b of banks; track b) { <option>{{ b }}</option> }</select></label>
      <label>Branch code <input name="branch" inputmode="numeric" [(ngModel)]="branchCode"></label>
      <label>Account number <input name="number" inputmode="numeric" [(ngModel)]="accountNumber"></label>
      <button class="cta" [disabled]="action.busy()">Save</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
      @if (action.done()) { <p class="yes" role="status">{{ action.done() }}</p> }
    </form>
  `,
  styles: `.line button { border: 0; background: none; color: var(--accent); font-size: .8rem; font-weight: 600; min-height: 36px; }`,
})
export class PhoneBeneficiaries {
  private readonly bank = inject(Bank);
  protected readonly action = new Action();
  protected readonly people = remote(() => this.bank.get<Beneficiary[]>('beneficiaries'));
  protected readonly banks = ['Capitec', 'FNB', 'Nedbank', 'Absa', 'Standard Bank'];
  protected name = '';
  protected bankName = 'Capitec';
  protected branchCode = '470010';
  protected accountNumber = '';

  protected add() {
    void this.action.run(async () => {
      const saved = await this.bank.post<Beneficiary>('beneficiaries', { name: this.name, bankName: this.bankName, branchCode: this.branchCode, accountNumber: this.accountNumber });
      this.name = this.accountNumber = '';
      await this.people.reload();
      return `${saved.name} is saved.`;
    });
  }

  protected remove(person: Beneficiary) {
    void this.action.run(async () => { await this.bank.delete(`beneficiaries/${person.id}`); await this.people.reload(); return `${person.name} is removed.`; });
  }
}

@Component({
  selector: 'gl-phone-pay',
  imports: [FormsModule],
  template: `
    <form (ngSubmit)="pay()">
      <label>Pay <select name="who" [(ngModel)]="who">@for (b of people.value(); track b.id) { <option [ngValue]="b.id">{{ b.name }}</option> }</select></label>
      <label>Amount in rand <input name="amount" type="number" inputmode="decimal" step="0.01" [(ngModel)]="amount"></label>
      <label>Reference <input name="reference" maxlength="20" [(ngModel)]="reference"></label>
      <div class="segments" role="group" aria-label="Speed">
        <button type="button" [attr.aria-pressed]="rail() === 'eft'" (click)="rail.set('eft')">Normal</button>
        <button type="button" [attr.aria-pressed]="rail() === 'instant'" (click)="rail.set('instant')">Instant</button>
      </div>
      <button class="cta" [disabled]="action.busy() || !who || !amount">{{ action.busy() ? 'Paying…' : 'Pay' }}</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
      @if (action.done()) { <p class="yes" role="status">{{ action.done() }}</p> }
    </form>
    <h3>Your payments</h3>
    <div class="sheet">
      @for (p of payments.value(); track p.id) {
        <div class="line"><span>{{ p.beneficiary }}<small>{{ day(p.createdAt) }}, {{ p.reference }}, {{ p.rail === 'eft' ? 'normal' : p.rail }}</small></span><b>{{ money(p.amount) }}<small>{{ readable(p.status) }}</small></b></div>
      } @empty { <p class="wait">{{ payments.error() || (payments.busy() ? 'Loading…' : 'No payments yet.') }}</p> }
    </div>
  `,
  styles: `b { text-align: right; }`,
})
export class PhonePay {
  private readonly bank = inject(Bank);
  private readonly phone = inject(PhoneState);
  protected readonly money = money;
  protected readonly day = day;
  protected readonly readable = readable;
  protected readonly action = new Action();
  protected readonly people = remote(async () => {
    if (!this.phone.has()('beneficiaries')) return [{ id: 1, name: 'City of Cape Town' }];
    const list = await this.bank.get<Beneficiary[]>('beneficiaries');
    if (!list.some(b => b.id === this.who)) this.who = list[0]?.id ?? 0;
    return list;
  });
  protected readonly payments = remote(() => this.bank.get<Payment[]>('payments'));
  protected readonly rail = signal('eft');
  protected who = 1;
  protected amount: number | null = 250;
  protected reference = 'Water and lights';
  private key = crypto.randomUUID();

  protected pay() {
    void this.action.run(async () => {
      await this.bank.post('payments', { fromAccountId: 1, beneficiaryId: this.who, amount: this.amount, reference: this.reference, rail: this.rail() }, { 'Idempotency-Key': this.key });
      this.key = crypto.randomUUID();
      this.phone.refresh();
      return `${money(this.amount ?? 0)} is on its way.`;
    });
  }
}

@Component({
  selector: 'gl-phone-approvals',
  imports: [FormsModule],
  template: `
    <p class="hint">You are signed in as {{ phone.user() === 'naledi' ? 'Naledi, who runs the company' : 'Sizwe, who looks after the money' }}.</p>
    <div class="segments" role="group" aria-label="Signed in as">
      <button type="button" [attr.aria-pressed]="phone.user() === 'naledi'" (click)="phone.signInAs('naledi')">Naledi</button>
      <button type="button" [attr.aria-pressed]="phone.user() === 'sizwe'" (click)="phone.signInAs('sizwe')">Sizwe</button>
    </div>
    <h3>Waiting for a second person</h3>
    <div class="sheet">
      @for (p of pending.value(); track p.id) {
        <div class="item">
          <div class="line"><span>{{ p.beneficiary }}<small>{{ p.reference }}, captured by {{ p.createdBy === 'sizwe' ? 'Sizwe' : 'Naledi' }}</small></span><b>{{ money(p.amount) }}</b></div>
          <div class="two">
            <button class="cta soft" type="button" [disabled]="action.busy()" (click)="decide(p, 'reject')">Reject</button>
            <button class="cta" type="button" [disabled]="action.busy() || !p.canApprove" (click)="decide(p, 'approve')">{{ p.canApprove ? 'Approve' : 'Not by you' }}</button>
          </div>
        </div>
      } @empty { <p class="wait">{{ pending.error() || (pending.busy() ? 'Loading…' : 'Nothing is waiting.') }}</p> }
    </div>
    @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
    @if (action.done()) { <p class="yes" role="status">{{ action.done() }}</p> }
    <h3>Capture a business payment</h3>
    <form (ngSubmit)="capture()">
      <label>Amount in rand <input name="amount" type="number" inputmode="decimal" step="0.01" [(ngModel)]="amount"></label>
      <label>Reference <input name="reference" maxlength="20" [(ngModel)]="reference"></label>
      <button class="cta" [disabled]="action.busy() || !amount">Send for approval</button>
    </form>
  `,
  styles: `
    .hint { margin-bottom: .6rem; }
    .two { display: grid; grid-template-columns: 1fr 1fr; gap: .5rem; padding-bottom: .9rem; }
    .two .cta { min-height: 42px; }
    .item + .item { border-top: 1px solid var(--line); }
    .oops, .yes { margin-top: .7rem; }
  `,
})
export class PhoneApprovals {
  protected readonly phone = inject(PhoneState);
  private readonly bank = inject(Bank);
  protected readonly money = money;
  protected readonly action = new Action();
  protected readonly pending = remote(() => this.bank.get<Approval[]>('approvals'));
  protected amount: number | null = 18500;
  protected reference = 'Shop fittings';

  protected capture() {
    void this.action.run(async () => {
      await this.bank.post('approvals', { fromAccountId: 1, beneficiaryId: 3, amount: this.amount, reference: this.reference });
      await this.pending.reload();
      return 'Captured. Now somebody else has to approve it.';
    });
  }

  protected decide(payment: Approval, decision: 'approve' | 'reject') {
    void this.action.run(async () => {
      await this.bank.post(`approvals/${payment.id}/${decision}`);
      this.phone.refresh();
      return decision === 'approve' ? `Approved. ${money(payment.amount)} is on its way.` : 'Rejected. No money moved.';
    });
  }
}

@Component({
  selector: 'gl-phone-vouchers',
  imports: [FormsModule],
  template: `
    <p class="hint">Send cash to somebody without a bank account. They draw it at a till with the code.</p>
    <form (ngSubmit)="buy()">
      <label>From <select name="from" [(ngModel)]="from">@for (a of spendable(); track a.id) { <option [ngValue]="a.id">{{ a.name }}, {{ money(a.available) }}</option> }</select></label>
      <label>Amount in rand <input name="amount" type="number" inputmode="decimal" [(ngModel)]="amount"></label>
      <button class="cta" [disabled]="action.busy() || !amount">Create voucher</button>
      @if (action.error()) { <p class="oops" role="alert">{{ action.error() }}</p> }
    </form>
    @if (voucher(); as v) { <div class="slip"><small>Voucher for {{ money(v.amount) }}</small><b>{{ v.code }}</b><small>Valid until {{ day(v.expiresAt) }}</small></div> }
  `,
  styles: `
    .hint { margin-bottom: .9rem; }
    .slip { display: grid; justify-items: center; gap: .3rem; margin-top: 1.2rem; padding: 1.3rem 1rem; border: 2px dashed #b9c6cf; border-radius: 14px; background: #fff; }
    .slip b { font: 700 1.3rem var(--mono); }
    .slip small { color: var(--soft); }
  `,
})
export class PhoneVouchers {
  private readonly bank = inject(Bank);
  private readonly phone = inject(PhoneState);
  protected readonly money = money;
  protected readonly day = day;
  protected readonly action = new Action();
  protected readonly accounts = remote(() => this.bank.get<Account[]>('accounts'));
  protected readonly spendable = computed(() => this.accounts.value()?.filter(a => a.kind === 'PrivateBank' || a.kind === 'Savings') ?? []);
  protected readonly voucher = signal<{ code: string; amount: number; expiresAt: string } | null>(null);
  protected from = 1;
  protected amount: number | null = 300;

  protected buy() {
    void this.action.run(async () => { this.voucher.set(await this.bank.post('vouchers', { accountId: this.from, amount: this.amount })); this.phone.refresh(); });
  }
}
