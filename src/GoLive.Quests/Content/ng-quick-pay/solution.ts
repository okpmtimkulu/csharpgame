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
      <label>Pay
        <select formControlName="beneficiaryId">
          <option [ngValue]="0" disabled>Choose someone</option>
          @for (person of beneficiaries(); track person.id) {
            <option [ngValue]="person.id">{{ person.name }}</option>
          }
        </select>
      </label>
      <label>Amount in rand <input type="number" inputmode="decimal" formControlName="amount" min="0.01" step="0.01"></label>
      <label>Reference <input formControlName="reference" maxlength="20"></label>
      <button type="submit" [disabled]="form.invalid || sending()">{{ sending() ? 'Paying…' : 'Pay' }}</button>
      @if (failure()) { <p role="alert">{{ failure() }}</p> }
      @if (success()) { <p role="status">{{ success() }}</p> }
    </form>
  `,
  styles: `
    form { display: grid; gap: .75rem; }
    label { display: grid; gap: .25rem; font-size: .85rem; }
    input, select, button { font: inherit; padding: .65rem .75rem; border-radius: .6rem; border: 1px solid rgb(0 0 0 / .2); background: white; color: inherit; }
    button { background: #25303b; color: white; border: 0; font-weight: 600; }
    button:disabled { opacity: .45; }
    p { margin: 0; font-size: .85rem; }
  `,
})
export class QuickPay {
  private readonly http = inject(HttpClient);

  readonly form = inject(NonNullableFormBuilder).group({
    beneficiaryId: [0, [Validators.required, Validators.min(1)]],
    amount: [0, [Validators.required, Validators.min(0.01)]],
    reference: ['', [Validators.required, Validators.maxLength(20)]],
  });

  readonly beneficiaries = signal<Beneficiary[]>([]);
  readonly sending = signal(false);
  readonly failure = signal('');
  readonly success = signal('');

  /** Belongs to one intention to pay. It only changes once that payment has gone through. */
  private key = crypto.randomUUID();

  constructor() {
    this.http.get<Beneficiary[]>('/bank/beneficiaries').subscribe({
      next: people => this.beneficiaries.set(people),
      error: () => this.failure.set("We can't load your beneficiaries right now."),
    });
  }

  pay() {
    if (this.form.invalid || this.sending()) return;
    this.sending.set(true);
    this.failure.set('');
    this.success.set('');

    const payment = { fromAccountId: 1, rail: 'eft', ...this.form.getRawValue() };
    this.http.post('/bank/payments', payment, { headers: { 'Idempotency-Key': this.key } }).subscribe({
      next: () => {
        this.sending.set(false);
        this.success.set('Paid. It is on its way.');
        this.key = crypto.randomUUID();
        this.form.reset();
      },
      error: (error: HttpErrorResponse) => {
        this.sending.set(false);
        this.failure.set(error.error?.detail ?? 'The payment did not go through. You can safely try again.');
      },
    });
  }
}
