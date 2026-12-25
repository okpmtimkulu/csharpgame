import { Component, inject, signal } from '@angular/core';
import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';

interface Beneficiary {
  id: number;
  name: string;
}

@Component({
  selector: 'kb-quick-pay',
  imports: [ReactiveFormsModule],
  template: `
    <form [formGroup]="form" (ngSubmit)="pay()">
      <label>Amount <input type="number" formControlName="amount" step="0.01"></label>
      <button type="submit">Pay</button>
    </form>
  `,
  styles: `
    form { display: grid; gap: .75rem; }
    label { display: grid; gap: .25rem; }
  `,
})
export class QuickPay {
  private readonly http = inject(HttpClient);

  readonly form = inject(NonNullableFormBuilder).group({
    amount: [0],
  });

  pay() {
  }
}
