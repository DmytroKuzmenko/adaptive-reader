import { HttpClient, HttpContext } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { AiUsage, Me } from './api-types';
import { SKIP_LOGIN_REDIRECT } from '../auth/unauthorized-interceptor';

/** Thin HTTP wrapper over `/api/auth` and `/api/me`. */
@Injectable({ providedIn: 'root' })
export class AccountApi {
  private readonly http = inject(HttpClient);

  login(password: string): Observable<void> {
    return this.http.post<void>('/api/auth/login', { password });
  }

  logout(): Observable<void> {
    return this.http.post<void>('/api/auth/logout', null);
  }

  /** `silent` leaves a 401 to the caller instead of redirecting to the login page (used by the auth guard). */
  me(silent = false): Observable<Me> {
    return this.http.get<Me>('/api/me', { context: new HttpContext().set(SKIP_LOGIN_REDIRECT, silent) });
  }

  /** MVP_SPEC S16. `month` is `YYYY-MM` (UTC). */
  aiUsage(month: string): Observable<AiUsage> {
    return this.http.get<AiUsage>('/api/me/ai-usage', { params: { month } });
  }

  updateSettings(explanationLanguage: string): Observable<Me> {
    return this.http.put<Me>('/api/me/settings', { explanationLanguage });
  }
}
