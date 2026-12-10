import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree, provideRouter } from '@angular/router';
import { Observable, firstValueFrom, isObservable } from 'rxjs';
import { authGuard } from './auth-guard';
import { Session } from './session';
import { unauthorizedInterceptor } from './unauthorized-interceptor';

function setup() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(withInterceptors([unauthorizedInterceptor])), provideHttpClientTesting(), provideRouter([])],
  });
  const run = () =>
    TestBed.runInInjectionContext(() =>
      authGuard({} as ActivatedRouteSnapshot, { url: '/read/doc-1' } as RouterStateSnapshot),
    );
  return { run, http: TestBed.inject(HttpTestingController), session: TestBed.inject(Session), router: TestBed.inject(Router) };
}

describe('authGuard', () => {
  it('passes without a request when the session is known', () => {
    const { run, http, session } = setup();
    session.set({ id: 'u', explanationLanguage: 'en', features: { explanations: true, speech: false } });

    expect(run()).toBe(true);
    http.expectNone('/api/me');
  });

  it('asks the API and remembers the user', async () => {
    const { run, http, session } = setup();
    const result = firstValueFrom(run() as Observable<boolean | UrlTree>);
    http.expectOne('/api/me').flush({ id: 'u', explanationLanguage: 'ru' });

    expect(await result).toBe(true);
    expect(session.me()?.explanationLanguage).toBe('ru');
  });

  it('redirects to the login page with the requested url on 401, without a second redirect from the interceptor', async () => {
    const { run, http, router } = setup();
    const navigate = vi.spyOn(router, 'navigate');
    const outcome = run();
    expect(isObservable(outcome)).toBe(true);
    const result = firstValueFrom(outcome as Observable<boolean | UrlTree>);
    http.expectOne('/api/me').flush({ code: 'unauthenticated' }, { status: 401, statusText: 'Unauthorized' });

    const tree = (await result) as UrlTree;
    expect(router.serializeUrl(tree)).toBe('/login?returnUrl=%2Fread%2Fdoc-1');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('lets the page load on other failures so it can show its own error', async () => {
    const { run, http } = setup();
    const result = firstValueFrom(run() as Observable<boolean | UrlTree>);
    http.expectOne('/api/me').flush({ code: 'internal_error' }, { status: 500, statusText: 'Error' });

    expect(await result).toBe(true);
  });
});
