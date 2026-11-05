import { HttpClient, HttpContext, HttpContextToken } from '@angular/common/http';
import { Injectable, computed, inject, signal } from '@angular/core';
import { Observable, finalize, firstValueFrom, tap } from 'rxjs';
import { Me } from '../api/api-types';
import { toAppError } from '../errors/problem-details';

/** `unknown` until the first `/api/me` answer; the guard waits for it. */
export type AuthStatus = 'unknown' | 'authenticated' | 'anonymous';

/**
 * Set on requests whose 401 is an expected answer (login, the startup "who am I" call) so the interceptor does not
 * treat it as an expired session.
 */
export const SKIP_UNAUTHORIZED_REDIRECT = new HttpContextToken<boolean>(() => false);

const QUIET = () => new HttpContext().set(SKIP_UNAUTHORIZED_REDIRECT, true);

/** Who is signed in. The session itself is an HttpOnly cookie the browser manages; this only mirrors what the server says. */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);

  private readonly statusSignal = signal<AuthStatus>('unknown');
  private readonly userSignal = signal<Me | undefined>(undefined);
  private readonly endedSignal = signal(false);
  private readonly startupErrorSignal = signal<string | undefined>(undefined);

  readonly status = this.statusSignal.asReadonly();
  readonly user = this.userSignal.asReadonly();
  readonly isAuthenticated = computed(() => this.statusSignal() === 'authenticated');
  /** True after a signed-in session was rejected by the server (expired or password changed). */
  readonly sessionEnded = this.endedSignal.asReadonly();
  /** Set when the server could not be reached at startup, so the login page can say so. */
  readonly startupError = this.startupErrorSignal.asReadonly();

  /** Asks the server who we are. Never rejects: any failure leaves the user anonymous. */
  async restore(): Promise<void> {
    try {
      const me = await firstValueFrom(this.http.get<Me>('/api/me', { context: QUIET() }));
      this.setSignedIn(me);
    } catch (failure) {
      const error = toAppError(failure);
      this.statusSignal.set('anonymous');
      this.userSignal.set(undefined);
      this.startupErrorSignal.set(error.status === 401 ? undefined : error.message);
    }
  }

  login(password: string): Observable<Me> {
    return this.http
      .post<Me>('/api/auth/login', { password }, { context: QUIET() })
      .pipe(tap((me) => this.setSignedIn(me)));
  }

  /** Ends the session on the server and forgets it here even if the request fails. */
  logout(): Observable<void> {
    return this.http
      .post<void>('/api/auth/logout', null, { context: QUIET() })
      .pipe(finalize(() => this.clear(false)));
  }

  updateExplanationLanguage(explanationLanguage: string): Observable<Me> {
    return this.http.put<Me>('/api/me/settings', { explanationLanguage }).pipe(tap((me) => this.userSignal.set(me)));
  }

  /** Called by the interceptor when the server answers 401 to a request that needed a session. */
  markSessionEnded(): void {
    this.clear(this.statusSignal() === 'authenticated');
  }

  private setSignedIn(me: Me): void {
    this.userSignal.set(me);
    this.statusSignal.set('authenticated');
    this.endedSignal.set(false);
    this.startupErrorSignal.set(undefined);
  }

  private clear(ended: boolean): void {
    this.userSignal.set(undefined);
    this.statusSignal.set('anonymous');
    this.endedSignal.set(ended);
  }
}
