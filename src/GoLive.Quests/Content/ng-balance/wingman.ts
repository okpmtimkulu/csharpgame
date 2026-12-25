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
    @if (loading()) { <p>Loading…</p> } @else {
      <div [class.blurred]="hidden()">
        <p class="total">{{ total() | currency:'ZAR':'R ' }}</p>
        <ul>
          @for (a of accounts(); track a.id) {
            <li>{{ a.name }} {{ a.balance | currency:'ZAR':'R ' }}</li>
          } @empty { <li>No accounts yet</li> }
        </ul>
      </div>
      <button (click)="hidden.set(!hidden())">{{ hidden() ? 'Show balances' : 'Hide balances' }}</button>
    }
  `,
  styles: `.blurred { filter: blur(8px); }`,
})
export class BalanceCard {
  private readonly http = inject(HttpClient);
  readonly loading = signal(true);
  readonly hidden = signal(false);
  readonly accounts = signal<Account[]>([]);
  readonly total = computed(() => this.accounts().reduce((sum, a) => sum + a.balance, 0));

  constructor() {
    this.http.get<Account[]>('/bank/accounts').subscribe(accounts => {
      this.accounts.set(accounts);
      this.loading.set(false);
    });
  }
}
