import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Me } from '../api/api-types';
import { AuthService, SKIP_UNAUTHORIZED_REDIRECT } from './auth.service';

const me: Me = { id: '00000000-0000-7000-8000-000000000001', explanationLanguage: 'en', features: { explanations: false, speech: false } };

function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  return { auth: TestBed.inject(AuthService), http: TestBed.inject(HttpTestingController) };
}

describe('AuthService', () => {
  it('starts unknown and becomes authenticated when /api/me answers', async () => {
    const { auth, http } = setup();
    expect(auth.status()).toBe('unknown');

    const done = auth.restore();
    const request = http.expectOne('/api/me');
    expect(request.request.context.get(SKIP_UNAUTHORIZED_REDIRECT)).toBe(true);
    request.flush(me);
    await done;

    expect(auth.status()).toBe('authenticated');
    expect(auth.user()).toEqual(me);
    expect(auth.sessionEnded()).toBe(false);
  });

  it('becomes anonymous without an error message on 401', async () => {
    const { auth, http } = setup();
    const done = auth.restore();
    http.expectOne('/api/me').flush({ code: 'unauthorized' }, { status: 401, statusText: 'Unauthorized' });
    await done;

    expect(auth.status()).toBe('anonymous');
    expect(auth.user()).toBeUndefined();
    expect(auth.startupError()).toBeUndefined();
  });

  it('becomes anonymous and remembers the problem when the server cannot be reached', async () => {
    const { auth, http } = setup();
    const done = auth.restore();
    http.expectOne('/api/me').error(new ProgressEvent('error'));
    await done;

    expect(auth.status()).toBe('anonymous');
    expect(auth.startupError()).toContain('Cannot reach the server');
  });

  it('login posts the password quietly and stores the user', () => {
    const { auth, http } = setup();
    auth.login('secret').subscribe();

    const request = http.expectOne('/api/auth/login');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ password: 'secret' });
    expect(request.request.context.get(SKIP_UNAUTHORIZED_REDIRECT)).toBe(true);
    request.flush(me);

    expect(auth.isAuthenticated()).toBe(true);
    expect(auth.user()?.id).toBe(me.id);
  });

  it('a failed login leaves the user anonymous', () => {
    const { auth, http } = setup();
    let status = 0;
    auth.login('nope').subscribe({ error: (e: { status: number }) => (status = e.status) });
    http.expectOne('/api/auth/login').flush({ code: 'invalid_credentials' }, { status: 401, statusText: 'Unauthorized' });

    expect(status).toBe(401);
    expect(auth.isAuthenticated()).toBe(false);
  });

  it('logout forgets the user even when the request fails', () => {
    const { auth, http } = setup();
    auth.login('secret').subscribe();
    http.expectOne('/api/auth/login').flush(me);

    auth.logout().subscribe({ error: () => undefined });
    http.expectOne('/api/auth/logout').flush(null, { status: 500, statusText: 'Server Error' });

    expect(auth.status()).toBe('anonymous');
    expect(auth.user()).toBeUndefined();
    expect(auth.sessionEnded()).toBe(false);
  });

  it('flags an ended session only if the user was signed in', () => {
    const { auth, http } = setup();
    auth.markSessionEnded();
    expect(auth.sessionEnded()).toBe(false);

    auth.login('secret').subscribe();
    http.expectOne('/api/auth/login').flush(me);
    auth.markSessionEnded();

    expect(auth.status()).toBe('anonymous');
    expect(auth.sessionEnded()).toBe(true);
  });

  it('updates the explanation language from the server answer', () => {
    const { auth, http } = setup();
    auth.updateExplanationLanguage('uk').subscribe();

    const request = http.expectOne('/api/me/settings');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ explanationLanguage: 'uk' });
    request.flush({ ...me, explanationLanguage: 'uk' });

    expect(auth.user()?.explanationLanguage).toBe('uk');
  });
});
