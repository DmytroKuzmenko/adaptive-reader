import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { Session } from './session';
import { unauthorizedInterceptor } from './unauthorized-interceptor';

function setup() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(withInterceptors([unauthorizedInterceptor])), provideHttpClientTesting(), provideRouter([])],
  });
  const router = TestBed.inject(Router);
  const navigate = vi.spyOn(router, 'navigate').mockResolvedValue(true);
  return { http: TestBed.inject(HttpClient), backend: TestBed.inject(HttpTestingController), session: TestBed.inject(Session), navigate };
}

describe('unauthorizedInterceptor', () => {
  it('forgets the session and goes to the login page on 401', () => {
    const { http, backend, session, navigate } = setup();
    session.set({ id: 'u', explanationLanguage: 'en', features: { explanations: true, speech: false } });
    let failed = false;
    http.get('/api/documents').subscribe({ error: () => (failed = true) });

    backend.expectOne('/api/documents').flush({ code: 'unauthenticated' }, { status: 401, statusText: 'Unauthorized' });

    expect(failed).toBe(true);
    expect(session.me()).toBeNull();
    expect(navigate).toHaveBeenCalledWith(['/login'], { queryParams: { returnUrl: '/' } });
  });

  it('leaves a failed login to the login page', () => {
    const { http, backend, navigate } = setup();
    http.post('/api/auth/login', { password: 'x' }).subscribe({ error: () => undefined });

    backend.expectOne('/api/auth/login').flush({ code: 'invalid_credentials' }, { status: 401, statusText: 'Unauthorized' });

    expect(navigate).not.toHaveBeenCalled();
  });

  it('ignores other errors', () => {
    const { http, backend, navigate } = setup();
    http.get('/api/documents').subscribe({ error: () => undefined });

    backend.expectOne('/api/documents').flush({ code: 'internal_error' }, { status: 500, statusText: 'Error' });

    expect(navigate).not.toHaveBeenCalled();
  });
});
