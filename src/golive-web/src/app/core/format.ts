const rand = new Intl.NumberFormat('en-ZA', { minimumFractionDigits: 2, maximumFractionDigits: 2 });
const whole = new Intl.NumberFormat('en-ZA', { maximumFractionDigits: 0 });

/** R 1 234,50 is how South Africa writes money. */
export const money = (value: number) => `${value < 0 ? '−' : ''}R ${rand.format(Math.abs(value))}`;
export const count = (value: number) => whole.format(value);
export const clock = (at: string) => new Date(at).toLocaleTimeString('en-ZA', { hour: '2-digit', minute: '2-digit', second: '2-digit' });
export const day = (at: string) => new Date(at).toLocaleDateString('en-ZA', { day: 'numeric', month: 'short' });
export const ms = (value: number) => (value >= 1000 ? `${(value / 1000).toFixed(1)} s` : value > 0 && value < 1 ? 'under 1 ms' : `${Math.round(value)} ms`);

export function pretty(json: string | null | undefined): string {
  if (!json) return '';
  try { return JSON.stringify(JSON.parse(json), null, 2); } catch { return json; }
}

export const serviceName = (id: string) => ({
  crm: 'Dynamics 365', kyc: 'KYC', aml: 'AML monitor', 'payments-hub': 'Payments hub', 'card-management': 'Card management', treasury: 'Treasury',
  'market-data': 'Market data', 'credit-bureau': 'Credit bureau', 'bank-db': 'Database',
}[id] ?? id);
