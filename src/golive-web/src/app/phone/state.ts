import { Injectable, Signal, computed, effect, inject, signal, untracked } from '@angular/core';
import { explain } from '../core/api';
import { Session, UserId } from '../core/bank';
import { Live } from '../core/live';

export interface Feature { id: string; title: string; icon: string; tab: Tab; quest: string; key?: string }
export type Tab = 'move' | 'cards' | 'wealth' | 'you';

/** What the finished app can do, and the ticket that brings each part. */
export const features: Feature[] = [
  { id: 'transactions', title: 'Transactions', icon: 'doc', tab: 'move', quest: 'transactions' },
  { id: 'transfer', title: 'Transfer', icon: 'swap', tab: 'move', quest: 'transfers' },
  { id: 'pay', title: 'Pay', icon: 'send', tab: 'move', quest: 'payments' },
  { id: 'beneficiaries', title: 'Beneficiaries', icon: 'people', tab: 'move', quest: 'beneficiaries' },
  { id: 'approvals', title: 'Approvals', icon: 'stamp', tab: 'move', quest: 'approvals' },
  { id: 'vouchers', title: 'Cash voucher', icon: 'ticket', tab: 'move', quest: 'vouchers' },
  { id: 'card-list', key: 'cards', title: 'My cards', icon: 'card', tab: 'cards', quest: 'cards' },
  { id: 'tap', title: 'Tap to pay', icon: 'tap', tab: 'cards', quest: 'programmable-card' },
  { id: 'rewards', title: 'Rewards', icon: 'gift', tab: 'cards', quest: 'functions' },
  { id: 'investments', title: 'Investments', icon: 'chart', tab: 'wealth', quest: 'investments' },
  { id: 'forex', title: 'Forex', icon: 'globe', tab: 'wealth', quest: 'forex' },
  { id: 'loans', title: 'Loans', icon: 'scale', tab: 'wealth', quest: 'loans' },
  { id: 'insights', title: 'Spending', icon: 'pie', tab: 'wealth', quest: 'insights' },
  { id: 'profile', title: 'Profile', icon: 'user', tab: 'you', quest: 'crm-profile' },
  { id: 'messages', title: 'Messages', icon: 'chat', tab: 'you', quest: 'messages' },
  { id: 'statements', title: 'Statements', icon: 'doc', tab: 'you', quest: 'sql-statement' },
  { id: 'callback', title: 'Call me back', icon: 'phone', tab: 'you', quest: 'audit-log' },
  { id: 'onboarding', title: 'Open an account', icon: 'plus', tab: 'you', quest: 'onboarding' },
];

/** The unlock key of a feature. The same as its id, except for the card list, because Cards is also a tab. */
export const keyOf = (id: string) => features.find(f => f.id === id)?.key ?? id;

@Injectable({ providedIn: 'root' })
export class PhoneState {
  private readonly live = inject(Live);
  private readonly session = inject(Session);

  readonly screen = signal('home');
  /** Screens load again when this changes: after a payment, a release, or a different person signing in. */
  readonly tick = signal(0);
  /** The dock is hidden on small windows until someone asks for it. */
  readonly open = signal(false);
  readonly user = this.session.user.asReadonly();
  readonly has = computed(() => { const keys = this.live.unlocks(); return (id: string) => keys.has(`phone:${keyOf(id)}`); });
  readonly awake = computed(() => this.has()('splash') || this.has()('home'));

  constructor() {
    let version = '';
    effect(() => {
      const now = this.live.heartbeat()?.version;
      if (!now || now === version) return;
      const first = version === '';
      version = now;
      if (!first) untracked(() => this.refresh());
    });
  }

  go(screen: string) {
    if (features.some(f => f.id === screen)) this.live.seen(`phone:${keyOf(screen)}`);
    this.screen.set(screen);
  }

  refresh() { this.tick.update(n => n + 1); }
  signInAs(user: UserId) { this.session.user.set(user); this.refresh(); }
}

export interface Remote<T> { value: Signal<T | null>; error: Signal<string>; busy: Signal<boolean>; reload: () => Promise<void> }

/** Loads something from the bank, and again whenever the phone refreshes. Call it from a constructor or a field. */
export function remote<T>(load: () => Promise<T>): Remote<T> {
  const state = inject(PhoneState);
  const value = signal<T | null>(null);
  const error = signal('');
  const busy = signal(true);
  let latest = 0;
  const reload = async () => {
    const turn = ++latest;
    busy.set(true);
    try {
      const answer = await load();
      if (turn === latest) { value.set(answer); error.set(''); }
    } catch (e) {
      if (turn === latest) { value.set(null); error.set(explain(e)); }
    } finally {
      if (turn === latest) busy.set(false);
    }
  };
  effect(() => { state.tick(); untracked(() => void reload()); });
  return { value: value.asReadonly(), error: error.asReadonly(), busy: busy.asReadonly(), reload };
}

/** One button press: busy while it runs, and an error in words when it fails. */
export class Action {
  readonly busy = signal(false);
  readonly error = signal('');
  readonly done = signal('');

  async run(work: () => Promise<string | void>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.error.set('');
    this.done.set('');
    try { this.done.set((await work()) || ''); } catch (e) { this.error.set(explain(e)); } finally { this.busy.set(false); }
  }
}

export interface Account { id: number; name: string; number: string; kind: string; currency: string; balance: number; available: number }
export interface Transaction { id: number; postedAt: string; description: string; category: string; amount: number }
export interface Beneficiary { id: number; name: string; bankName: string; branchCode: string; accountNumber: string }
export interface Payment { id: string; beneficiary: string; amount: number; reference: string; rail: string; status: string; createdAt: string }
export interface Approval { id: string; beneficiary: string; amount: number; reference: string; createdBy: string; canApprove: boolean }
export interface BankCard { id: number; nickname: string; last4: string; kind: string; isFrozen: boolean; dailyLimit: number }
