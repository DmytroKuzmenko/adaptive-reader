import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { AuthService } from './auth.service';

// Dependencies are injected before the first `await`: inject() only works synchronously inside the guard call.

/** Protects every page except the login page; remembers where the user wanted to go. */
export const authGuard: CanActivateFn = async (_route, state) => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (auth.status() === 'unknown') await auth.restore();
  return auth.isAuthenticated() || router.createUrlTree(['/login'], { queryParams: { returnUrl: state.url } });
};

/** The login page is for signed-out users only. */
export const guestGuard: CanActivateFn = async () => {
  const auth = inject(AuthService);
  const router = inject(Router);
  if (auth.status() === 'unknown') await auth.restore();
  return !auth.isAuthenticated() || router.createUrlTree(['/library']);
};
