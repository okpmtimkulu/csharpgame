import { HttpClient, HttpErrorResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { firstValueFrom } from 'rxjs';

/** What went wrong, in words that can go on the screen. */
export function explain(error: unknown): string {
  if (error instanceof HttpErrorResponse) {
    if (error.status === 0) return 'The studio does not answer. Is it still running?';
    const body = error.error as { detail?: string; title?: string; errors?: Record<string, string[]> } | string | null;
    if (body && typeof body === 'object') {
      const first = body.errors && Object.values(body.errors)[0]?.[0];
      return first || body.detail || body.title || `The server answered ${error.status}.`;
    }
    return typeof body === 'string' && body.length > 0 && body.length < 200 ? body : `The server answered ${error.status}.`;
  }
  return error instanceof Error ? error.message : String(error);
}

@Injectable({ providedIn: 'root' })
export class Api {
  private readonly http = inject(HttpClient);

  get<T>(path: string) { return firstValueFrom(this.http.get<T>(`/api/${path}`)); }
  post<T>(path: string, body: unknown = {}) { return firstValueFrom(this.http.post<T>(`/api/${path}`, body)); }
  put<T>(path: string, body: unknown = {}) { return firstValueFrom(this.http.put<T>(`/api/${path}`, body)); }
}
