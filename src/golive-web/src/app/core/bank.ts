import { HttpClient, HttpHeaders, HttpInterceptorFn } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { firstValueFrom, from, switchMap } from 'rxjs';

export type UserId = 'naledi' | 'sizwe';

/** The session on the phone. Components that the player writes use it too, through the interceptor below. */
@Injectable({ providedIn: 'root' })
export class Session {
  readonly user = signal<UserId>('naledi');
  private tokens = new Map<UserId, Promise<string>>();

  token(): Promise<string> {
    const user = this.user();
    let token = this.tokens.get(user);
    if (!token) {
      token = fetch('/api/identity/token', { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ userId: user }) })
        .then(async answer => (await answer.json()).token as string);
      token.catch(() => this.tokens.delete(user));
      this.tokens.set(user, token);
    }
    return token;
  }

  /** The keys of the identity provider change when the studio restarts, so old tokens stop working. */
  renew() { this.tokens.clear(); }
}

/** Signs in every call to the bank, unless the caller has set an Authorization header itself. */
export const bankToken: HttpInterceptorFn = (request, next) => {
  if (!request.url.startsWith('/bank/') || request.headers.has('Authorization')) return next(request);
  return from(inject(Session).token()).pipe(switchMap(token => next(request.clone({ setHeaders: { Authorization: `Bearer ${token}` } }))));
};

@Injectable({ providedIn: 'root' })
export class Bank {
  private readonly http = inject(HttpClient);

  get<T>(path: string) { return firstValueFrom(this.http.get<T>(`/bank/${path}`)); }
  post<T>(path: string, body: unknown = {}, headers: Record<string, string> = {}) { return firstValueFrom(this.http.post<T>(`/bank/${path}`, body, { headers: new HttpHeaders(headers) })); }
  patch<T>(path: string, body: unknown) { return firstValueFrom(this.http.patch<T>(`/bank/${path}`, body)); }
  delete(path: string) { return firstValueFrom(this.http.delete(`/bank/${path}`)); }
}
