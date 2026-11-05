import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from './auth.service';
import { unauthorizedInterceptor } from './unauthorized.interceptor';

const me = { id: 'u', explanationLanguage: 'en', features: { explanations: false, speech: false } };

function setup() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(withInterceptors([unauthorizedInterceptor])), provideHttpClientTesting(), provideRouter([])],
  });
  const router = TestBed.inject(Router);
  const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
  return { http: TestBed.inject(HttpClient), controller: TestBed.inject(HttpTestingController), auth: TestBed.inject(AuthService), router, navigate };
}

describe('unauthorizedInterceptor', () => {
  it('ends the session and goes to the login page on 401', () => {
    const { http, controller, auth, router, navigate } = setup();
    auth.login('x').subscribe();
    controller.expectOne('/api/auth/login').flush(me);
    vi.spyOn(router, 'url', 'get').mockReturnValue('/read/a/b');

    let failed = 0;
    http.get('/api/documents').subscribe({ error: (e: { status: number }) => (failed = e.status) });
    controller.expectOne('/api/documents').flush({ code: 'unauthorized' }, { status: 401, statusText: 'Unauthorized' });

    expect(failed).toBe(401); // the caller still sees the error
    expect(auth.status()).toBe('anonymous');
    expect(auth.sessionEnded()).toBe(true);
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/read/a/b' } });
  });

  it('does not navigate again when already on the login page', () => {
    const { http, controller, router, navigate } = setup();
    vi.spyOn(router, 'url', 'get').mockReturnValue('/login?returnUrl=%2Flibrary');

    http.get('/api/documents').subscribe({ error: () => undefined });
    controller.expectOne('/api/documents').flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(navigate).not.toHaveBeenCalled();
  });

  it('ignores 401s of the login call and the startup check', () => {
    const { auth, controller, navigate } = setup();

    auth.login('wrong').subscribe({ error: () => undefined });
    controller.expectOne('/api/auth/login').flush({ code: 'invalid_credentials' }, { status: 401, statusText: 'Unauthorized' });
    void auth.restore();
    controller.expectOne('/api/me').flush({}, { status: 401, statusText: 'Unauthorized' });

    expect(navigate).not.toHaveBeenCalled();
  });

  it('leaves other failures alone', () => {
    const { http, controller, auth, navigate } = setup();
    auth.login('x').subscribe();
    controller.expectOne('/api/auth/login').flush(me);

    http.get('/api/documents').subscribe({ error: () => undefined });
    controller.expectOne('/api/documents').flush({}, { status: 500, statusText: 'Server Error' });
    http.get('/api/documents').subscribe({ error: () => undefined });
    controller.expectOne('/api/documents').flush({}, { status: 403, statusText: 'Forbidden' });

    expect(auth.status()).toBe('authenticated');
    expect(navigate).not.toHaveBeenCalled();
  });
});
