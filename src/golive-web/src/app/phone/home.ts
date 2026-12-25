import { Component, ComponentRef, DestroyRef, ViewContainerRef, computed, effect, inject, input, signal, untracked, viewChild } from '@angular/core';
import { Bank } from '../core/bank';
import { day, money } from '../core/format';
import { Live } from '../core/live';
import { instantiate } from '../core/player-component';
import { Icon } from '../ui/icon';
import { Account, PhoneState, Transaction, features, keyOf, remote } from './state';

/** Shows a component the player wrote, from the JavaScript that was built when it shipped. */
@Component({
  selector: 'gl-player-component',
  template: `
    <section [attr.aria-label]="'Your component: ' + name()">
      <ng-container #slot/>
      @if (problem()) { <p class="oops" role="alert">Your component stopped: {{ problem() }}</p> }
    </section>
    <p class="hint">Built by you, {{ name() }}</p>`,
  styles: `
    section { background: #fff; border-radius: 16px; padding: 1rem; }
    .hint { margin: .35rem 1rem 0; color: var(--soft); font-size: .72rem; }
  `,
})
export class PlayerComponent {
  readonly script = input.required<string>();
  readonly name = input.required<string>();
  protected readonly problem = signal('');
  private readonly slot = viewChild.required('slot', { read: ViewContainerRef });

  constructor() {
    const phone = inject(PhoneState);
    let ref: ComponentRef<unknown> | undefined;
    effect(() => {
      const script = this.script();
      const slot = this.slot();
      phone.tick();
      untracked(() => {
        slot.clear();
        this.problem.set('');
        try { ref = slot.createComponent(instantiate(script)); } catch (e) { this.problem.set(e instanceof Error ? e.message : String(e)); }
      });
    });
    inject(DestroyRef).onDestroy(() => ref?.destroy());
  }
}

@Component({
  selector: 'gl-phone-home',
  imports: [Icon, PlayerComponent],
  template: `
    <header>
      <p>{{ greeting }}, {{ phone.user() === 'naledi' ? 'Naledi' : 'Sizwe' }}</p>
      @if (phone.has()('approvals')) {
        <button type="button" (click)="phone.signInAs(phone.user() === 'naledi' ? 'sizwe' : 'naledi')" title="Naledi and Sizwe share the business account">Switch</button>
      }
    </header>

    @if (balanceCard(); as script) { <gl-player-component [script]="script" name="BalanceCard"/> }
    @else {
      @if (accounts.error()) { <p class="oops" role="alert">{{ accounts.error() }}</p> }
      @for (account of accounts.value(); track account.id; let first = $first) {
        <button class="account" type="button" [class.main]="first" (click)="open(account.id)">
          <span>{{ account.name }}<small>{{ account.number }}</small></span>
          <b>{{ money(account.balance) }}<small>{{ money(account.available) }} available</small></b>
        </button>
      } @empty { @if (accounts.busy()) { <p class="wait">Loading your accounts…</p> } }
    }

    @if (quickPay(); as script) { <h3>Quick pay</h3><gl-player-component [script]="script" name="QuickPay"/> }

    @if (actions().length) {
      <h3>What would you like to do?</h3>
      <nav>
        @for (f of actions(); track f.id) {
          <button type="button" (click)="phone.go(f.id)">
            <span><gl-icon [name]="f.icon"/>@if (live.fresh().has('phone:' + keyOf(f.id))) { <i class="dot" title="New"></i> }</span>{{ f.title }}
          </button>
        }
      </nav>
    }

    @if (recent.value()?.length) {
      <h3>Latest</h3>
      <div class="sheet">
        @for (t of recent.value(); track t.id) {
          <div class="line"><span>{{ t.description }}<small>{{ day(t.postedAt) }}, {{ t.category }}</small></span><b [class.plus]="t.amount > 0">{{ money(t.amount) }}</b></div>
        }
      </div>
    }
  `,
  styles: `
    header { display: flex; justify-content: space-between; align-items: center; margin: .6rem 0 .9rem; font-size: 1.02rem; font-weight: 680; font-stretch: 112%; }
    header button { border: 0; border-radius: 8px; min-height: 32px; padding: 0 .65rem; background: #dfe7ec; font-size: .75rem; font-weight: 600; }
    .account { display: flex; justify-content: space-between; align-items: end; gap: .8rem; width: 100%; margin-bottom: .5rem; padding: .85rem 1rem; border: 0; border-radius: 16px; background: #fff; color: inherit; text-align: left; font-weight: 600; }
    .account small { display: block; font-weight: 450; font-size: .74rem; color: var(--soft); }
    .account b { text-align: right; font-variant-numeric: tabular-nums; white-space: nowrap; }
    /* The barring on a kestrel's back. */
    .main { min-height: 118px; background: #a5411b radial-gradient(ellipse 7px 3px at 50% 50%, #25303b 98%, transparent) 0 0 / 34px 22px; background-blend-mode: normal; color: #fff; position: relative; overflow: hidden; }
    .main::before { content: ''; position: absolute; inset: 0; background: linear-gradient(100deg, #8f3614 52%, rgb(143 54 20 / .35)); }
    .main > * { position: relative; }
    .main small { color: #ffe3d6; }
    .main b { font-size: 1.25rem; font-weight: 700; }
    nav { display: grid; grid-template-columns: repeat(4, 1fr); gap: .8rem .3rem; }
    nav button { display: grid; justify-items: center; gap: .35rem; border: 0; background: none; color: inherit; font-size: .7rem; line-height: 1.2; font-weight: 550; padding: 0; }
    nav span { position: relative; display: grid; place-items: center; width: 48px; height: 48px; border-radius: 15px; background: #25303b; color: #fff; font-size: 1.1rem; }
    nav button:hover span { background: var(--accent); }
    nav .dot { position: absolute; top: -2px; right: -2px; width: 12px; height: 12px; border: 2px solid var(--paper); }
  `,
})
export class PhoneHome {
  protected readonly phone = inject(PhoneState);
  protected readonly live = inject(Live);
  private readonly bank = inject(Bank);
  protected readonly money = money;
  protected readonly keyOf = keyOf;
  protected readonly day = day;
  protected readonly greeting = (h => (h < 12 ? 'Good morning' : h < 18 ? 'Good afternoon' : 'Good evening'))(new Date().getHours());

  protected readonly accounts = remote(async () => (this.phone.has()('home') ? await this.bank.get<Account[]>('accounts') : []));
  protected readonly recent = remote(async () => (this.phone.has()('transactions') ? (await this.bank.get<{ items: Transaction[] }>('accounts/1/transactions?pageSize=4')).items : []));
  protected readonly actions = computed(() => features.filter(f => this.phone.has()(f.id)));
  protected readonly balanceCard = computed(() => this.live.game()?.components['ng-balance']);
  protected readonly quickPay = computed(() => (this.phone.has()('pay') && this.phone.has()('beneficiaries') ? this.live.game()?.components['ng-quick-pay'] : undefined));

  constructor() {
    this.live.seen('phone:home');
    let known = 0;
    effect(() => {
      const size = this.live.unlocks().size;
      if (size !== known && known) untracked(() => this.phone.refresh());
      known = size;
    });
  }

  protected open(account: number) {
    if (!this.phone.has()('transactions')) return;
    chosenAccount.set(account);
    this.phone.go('transactions');
  }
}

/** The account that the transactions screen shows. */
export const chosenAccount = signal(1);
