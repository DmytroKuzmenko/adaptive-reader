import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { LoginPage } from './login-page';

const me = { id: 'u', explanationLanguage: 'en', features: { explanations: false, speech: false } };

function setup(returnUrl: string | null = null) {
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      { provide: ActivatedRoute, useValue: { snapshot: { queryParamMap: { get: () => returnUrl } } } },
    ],
  });
  const navigateByUrl = vi.spyOn(TestBed.inject(Router), 'navigateByUrl').mockResolvedValue(true);
  const fixture = TestBed.createComponent(LoginPage);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const http = TestBed.inject(HttpTestingController);
  const password = () => el.querySelector('input[formControlName=password]') as HTMLInputElement;
  const button = () => el.querySelector('button[type=submit]') as HTMLButtonElement;
  const type = (value: string) => {
    password().value = value;
    password().dispatchEvent(new Event('input'));
  };
  const submit = () => {
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  };
  return { fixture, el, http, password, button, type, submit, navigateByUrl };
}

describe('LoginPage', () => {
  it('asks for a password with the right autocomplete hint and does not call the API when empty', () => {
    const { fixture, el, http, password, submit } = setup();
    expect(password().type).toBe('password');
    expect(password().getAttribute('autocomplete')).toBe('current-password');

    submit();
    fixture.detectChanges();

    http.expectNone('/api/auth/login');
    expect(el.textContent).toContain('Enter your password.');
  });

  it('shows a loading state, disables the button and then opens the page the user wanted', () => {
    const { fixture, http, button, type, submit, navigateByUrl } = setup('/read/a/b');
    type('secret');
    submit();

    expect(button().disabled).toBe(true);
    expect(button().textContent).toContain('Signing in');
    const request = http.expectOne('/api/auth/login');
    expect(request.request.body).toEqual({ password: 'secret' });
    submit(); // a second tap while loading is ignored
    http.expectNone('/api/auth/login');

    request.flush(me);
    fixture.detectChanges();
    expect(navigateByUrl).toHaveBeenCalledWith('/read/a/b');
  });

  it('goes to the library when there is no return address', () => {
    const { http, type, submit, navigateByUrl } = setup();
    type('secret');
    submit();
    http.expectOne('/api/auth/login').flush(me);

    expect(navigateByUrl).toHaveBeenCalledWith('/library');
  });

  it('never follows a return address that leaves the app', () => {
    const { http, type, submit, navigateByUrl } = setup('https://evil.example/phish');
    type('secret');
    submit();
    http.expectOne('/api/auth/login').flush(me);

    expect(navigateByUrl).toHaveBeenCalledWith('/library');
  });

  it('shows a wrong-password message, clears the field and enables another attempt', () => {
    const { fixture, el, http, password, button, type, submit, navigateByUrl } = setup();
    type('wrong');
    submit();
    http.expectOne('/api/auth/login').flush({ code: 'invalid_credentials', title: 'Sign-in failed.' }, { status: 401, statusText: 'Unauthorized' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('The password is not correct.');
    expect(button().disabled).toBe(false);
    expect(password().value).toBe('');
    expect(navigateByUrl).not.toHaveBeenCalled();
  });

  it('explains rate limiting', () => {
    const { fixture, el, http, type, submit } = setup();
    type('wrong');
    submit();
    http.expectOne('/api/auth/login').flush({ code: 'too_many_requests' }, { status: 429, statusText: 'Too Many Requests' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('Too many attempts');
  });

  it('can show and hide the password', () => {
    const { fixture, el, password } = setup();
    (el.querySelector('button[aria-label="Show password"]') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(password().type).toBe('text');
    expect(el.querySelector('button[aria-label="Hide password"]')).not.toBeNull();
  });
});
