import { Component, computed, inject, signal } from '@angular/core';
import { CurrencyPipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';

interface Account {
  id: number;
  name: string;
  balance: number;
}

@Component({
  selector: 'kb-balance-card',
  imports: [CurrencyPipe],
  template: `
    @if (state() === 'loading') {
      <p>Loading your accounts…</p>
    } @else if (state() === 'failed') {
      <p role="alert">We can't show your accounts right now. Please try again in a minute.</p>
    } @else {
      <header>
        <p class="total">{{ hidden() ? '•••••' : (total() | currency:'ZAR':'R ') }}</p>
        <button type="button" (click)="hidden.set(!hidden())">{{ hidden() ? 'Show balances' : 'Hide balances' }}</button>
      </header>
      <ul>
        @for (account of accounts(); track account.id) {
          <li>
            <span>{{ account.name }}</span>
            <b>{{ hidden() ? '•••••' : (account.balance | currency:'ZAR':'R ') }}</b>
          </li>
        } @empty {
          <li>No accounts yet</li>
        }
      </ul>
    }
  `,
  styles: `
    header { display: flex; justify-content: space-between; align-items: center; gap: .5rem; }
    .total { font-size: 1.35rem; font-weight: 700; margin: 0; }
    .total, b, button { white-space: nowrap; }
    button { border: 1px solid currentColor; border-radius: 99px; background: none; color: inherit; font: inherit; font-size: .75rem; padding: .5rem .7rem; }
    ul { list-style: none; margin: 1rem 0 0; padding: 0; }
    li { display: flex; justify-content: space-between; gap: 1rem; padding: .6rem 0; border-top: 1px solid rgb(0 0 0 / .1); }
  `,
})
export class BalanceCard {
  private readonly http = inject(HttpClient);

  readonly state = signal<'loading' | 'ready' | 'failed'>('loading');
  readonly accounts = signal<Account[]>([]);
  readonly hidden = signal(false);
  readonly total = computed(() => this.accounts().reduce((sum, account) => sum + account.balance, 0));

  constructor() {
    this.http.get<Account[]>('/bank/accounts').subscribe({
      next: accounts => {
        this.accounts.set(accounts);
        this.state.set('ready');
      },
      error: () => this.state.set('failed'),
    });
  }
}
