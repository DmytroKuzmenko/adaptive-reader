import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { LoginPage, safeReturnUrl } from './login-page';

function setup(returnUrl?: string) {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
  });
  const fixture = TestBed.createComponent(LoginPage);
  if (returnUrl) fixture.componentRef.setInput('returnUrl', returnUrl);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const navigate = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  const signIn = (password: string) => {
    const input = el.querySelector('input[type=password]') as HTMLInputElement;
    input.value = password;
    input.dispatchEvent(new Event('input'));
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  };
  return { fixture, el, http: TestBed.inject(HttpTestingController), navigate, signIn };
}

describe('LoginPage', () => {
  it('signs in and returns to the requested page', () => {
    const { http, navigate, signIn } = setup('/read/doc-1');
    signIn('secret');

    const request = http.expectOne('/api/auth/login');
    expect(request.request.body).toEqual({ password: 'secret' });
    request.flush(null, { status: 204, statusText: 'No Content' });
    expect(navigate).toHaveBeenCalledWith('/read/doc-1');
  });

  it('shows the error and stays on the page for a wrong password', () => {
    const { fixture, el, http, navigate, signIn } = setup();
    signIn('wrong');

    http.expectOne('/api/auth/login').flush({ code: 'invalid_credentials' }, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('Wrong password.');
    expect(navigate).not.toHaveBeenCalled();
  });

  it('explains the rate limit', () => {
    const { fixture, el, http, signIn } = setup();
    signIn('wrong');

    http.expectOne('/api/auth/login').flush({ code: 'rate_limited' }, { status: 429, statusText: 'Too Many Requests' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('Too many attempts');
  });

  it('does not call the API without a password', () => {
    const { http, signIn } = setup();
    signIn('');

    http.expectNone('/api/auth/login');
  });
});

describe('safeReturnUrl', () => {
  it.each([
    [undefined, '/library'],
    ['/read/a/b', '/read/a/b'],
    ['https://evil.example', '/library'],
    ['//evil.example', '/library'],
    ['/login', '/library'],
  ])('%s -> %s', (input, expected) => {
    expect(safeReturnUrl(input)).toBe(expected);
  });
});

describe('LoginPage in the demo (MVP_SPEC S17)', () => {
  it('offers to open the demo without a password', async () => {
    const { fixture, el, http, navigate } = setup('/library');
    const { DemoMode } = await import('../../core/demo/demo-mode');
    const demo = TestBed.inject(DemoMode);
    demo.load().subscribe();
    http.expectOne('/api/demo').flush({ enabled: true, repositoryUrl: null });
    fixture.detectChanges();

    const button = Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Open the demo'))!;
    button.click();
    const request = http.expectOne('/api/auth/demo');
    expect(request.request.method).toBe('POST');
    request.flush(null, { status: 204, statusText: 'No Content' });

    expect(navigate).toHaveBeenCalledWith('/library');
  });

  it('shows no demo button on a normal instance', () => {
    const { el } = setup();

    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.includes('Open the demo'))).toBe(false);
  });
});
