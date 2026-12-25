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
    <p class="total">{{ 0 | currency:'ZAR':'R ' }}</p>
  `,
  styles: `
    .total { font-size: 2rem; font-weight: 700; margin: 0; }
  `,
})
export class BalanceCard {
  private readonly http = inject(HttpClient);

  readonly accounts = signal<Account[]>([]);
}
