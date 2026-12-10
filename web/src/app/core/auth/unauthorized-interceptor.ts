import { HttpContextToken, HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Router } from '@angular/router';
import { catchError, throwError } from 'rxjs';
import { Session } from './session';

/** Set on a request whose 401 the caller handles itself (the login call, the guard's session check). */
export const SKIP_LOGIN_REDIRECT = new HttpContextToken<boolean>(() => false);

/** Any other 401 means the session is gone: forget it and go to the login page, remembering where we were. */
export const unauthorizedInterceptor: HttpInterceptorFn = (request, next) => {
  const router = inject(Router);
  const session = inject(Session);
  return next(request).pipe(
    catchError((error: unknown) => {
      const handledByCaller = request.context.get(SKIP_LOGIN_REDIRECT) || request.url.startsWith('/api/auth/');
      if (error instanceof HttpErrorResponse && error.status === 401 && !handledByCaller) {
        session.clear();
        const returnUrl = router.url.startsWith('/login') ? undefined : router.url;
        void router.navigate(['/login'], { queryParams: returnUrl ? { returnUrl } : {} });
      }
      return throwError(() => error);
    }),
  );
};
