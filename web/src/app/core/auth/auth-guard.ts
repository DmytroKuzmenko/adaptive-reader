import { HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { catchError, map, of } from 'rxjs';
import { AccountApi } from '../api/account-api';
import { Session } from './session';

/**
 * Lets the navigation through when the session is known or `GET /api/me` succeeds; otherwise sends the user to the
 * login page with the requested URL. Non-401 failures (server down) let the page load and show its own error.
 */
export const authGuard: CanActivateFn = (_route, state) => {
  const session = inject(Session);
  const router = inject(Router);
  if (session.me()) return true;

  return inject(AccountApi)
    .me(true)
    .pipe(
      map((me) => {
        session.set(me);
        return true;
      }),
      catchError((error: unknown) =>
        of(
          error instanceof HttpErrorResponse && error.status === 401
            ? router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } })
            : true,
        ),
      ),
    );
};
