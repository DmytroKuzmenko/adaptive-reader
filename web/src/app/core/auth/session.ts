import { Injectable, signal } from '@angular/core';
import { Me } from '../api/api-types';

/**
 * What the client knows about the signed-in user. The auth cookie is HttpOnly, so "signed in" is learned from
 * `GET /api/me` and forgotten on logout or on any 401.
 */
@Injectable({ providedIn: 'root' })
export class Session {
  private readonly current = signal<Me | null>(null);

  readonly me = this.current.asReadonly();

  set(me: Me): void {
    this.current.set(me);
  }

  clear(): void {
    this.current.set(null);
  }
}
