import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, catchError, of, tap } from 'rxjs';

export interface DemoInfo {
  enabled: boolean;
  repositoryUrl: string | null;
}

/**
 * Whether this instance is the public read-only demo (MVP_SPEC S17). Asked once, before sign-in; the UI hides
 * actions the demo refuses, and the reader keeps no progress on the server.
 */
@Injectable({ providedIn: 'root' })
export class DemoMode {
  private readonly http = inject(HttpClient);
  private readonly info = signal<DemoInfo>({ enabled: false, repositoryUrl: null });
  private loaded = false;

  readonly enabled = () => this.info().enabled;
  readonly repositoryUrl = () => this.info().repositoryUrl;

  load(): Observable<DemoInfo> {
    if (this.loaded) return of(this.info());
    return this.http.get<DemoInfo>('/api/demo').pipe(
      tap((info) => {
        this.loaded = true;
        this.info.set(info);
      }),
      // An older server or a network error: behave as a normal instance.
      catchError(() => of(this.info())),
    );
  }

  enter(): Observable<void> {
    return this.http.post<void>('/api/auth/demo', null);
  }
}
