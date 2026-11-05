import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { authGuard, guestGuard } from './auth.guard';

const me = { id: 'u', explanationLanguage: 'en', features: { explanations: false, speech: false } };

function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
  const http = TestBed.inject(HttpTestingController);
  const run = (guard: typeof authGuard, url = '/read/a/b') =>
    TestBed.runInInjectionContext(() => guard({} as ActivatedRouteSnapshot, { url } as RouterStateSnapshot));
  return { http, run };
}

describe('route guards', () => {
  it('sends an anonymous visitor to the login page and remembers the target', async () => {
    const { http, run } = setup();
    const result = run(authGuard, '/read/a/b?x=1');
    http.expectOne('/api/me').flush({}, { status: 401, statusText: 'Unauthorized' });

    const tree = (await result) as UrlTree;
    expect(tree.toString()).toBe('/login?returnUrl=%2Fread%2Fa%2Fb%3Fx%3D1');
  });

  it('lets a signed-in user through and asks the server only once', async () => {
    const { http, run } = setup();
    const first = run(authGuard);
    http.expectOne('/api/me').flush(me);
    expect(await first).toBe(true);

    expect(await run(authGuard)).toBe(true);
    http.expectNone('/api/me');
  });

  it('keeps signed-in users away from the login page', async () => {
    const { http, run } = setup();
    const result = run(guestGuard);
    http.expectOne('/api/me').flush(me);

    expect(((await result) as UrlTree).toString()).toBe('/library');
  });

  it('shows the login page to an anonymous visitor', async () => {
    const { http, run } = setup();
    const result = run(guestGuard);
    http.expectOne('/api/me').flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(await result).toBe(true);
  });
});
