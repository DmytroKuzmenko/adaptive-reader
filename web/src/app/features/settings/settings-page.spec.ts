import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { SettingsPage } from './settings-page';

const me = { id: 'u', explanationLanguage: 'en', features: { explanations: false, speech: false } };

async function setup(language = 'en') {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
  const http = TestBed.inject(HttpTestingController);
  const auth = TestBed.inject(AuthService);
  auth.login('x').subscribe();
  http.expectOne('/api/auth/login').flush({ ...me, explanationLanguage: language });

  const fixture = TestBed.createComponent(SettingsPage);
  fixture.detectChanges();
  await fixture.whenStable();
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const select = () => el.querySelector('select') as HTMLSelectElement;
  const choose = (value: string) => {
    select().value = value;
    select().dispatchEvent(new Event('change'));
    fixture.detectChanges();
  };
  const submit = () => {
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  };
  return { fixture, el, http, auth, select, choose, submit };
}

describe('SettingsPage', () => {
  it('shows the stored language', async () => {
    const { select } = await setup('de');
    expect(select().value).toBe('de');
  });

  it('saves a chosen language', async () => {
    const { http, choose, submit, auth } = await setup();
    choose('uk');
    submit();

    const request = http.expectOne('/api/me/settings');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ explanationLanguage: 'uk' });
    request.flush({ ...me, explanationLanguage: 'uk' });
    expect(auth.user()?.explanationLanguage).toBe('uk');
  });

  it('shows the custom code field for a language that is not in the list', async () => {
    const { el, select } = await setup('pl');
    expect(select().value).toBe('other');
    expect((el.querySelector('input[formControlName=custom]') as HTMLInputElement).value).toBe('pl');
  });

  it('refuses an invalid custom code without calling the server', async () => {
    const { fixture, el, http, choose, submit } = await setup();
    choose('other');
    const input = el.querySelector('input[formControlName=custom]') as HTMLInputElement;
    input.value = 'not a code';
    input.dispatchEvent(new Event('input'));
    submit();
    fixture.detectChanges();

    http.expectNone('/api/me/settings');
    expect(el.textContent).toContain('Enter a language code');
  });

  it('sends a valid custom code normalised', async () => {
    const { el, http, choose, submit } = await setup();
    choose('other');
    const input = el.querySelector('input[formControlName=custom]') as HTMLInputElement;
    input.value = ' PT-br ';
    input.dispatchEvent(new Event('input'));
    submit();

    expect(http.expectOne('/api/me/settings').request.body).toEqual({ explanationLanguage: 'pt-br' });
  });

  it('shows the server message when saving fails', async () => {
    const { fixture, el, http, choose, submit } = await setup();
    choose('de');
    submit();
    http.expectOne('/api/me/settings').flush({ code: 'invalid_explanation_language' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('language code');
  });

  it('signs out and returns to the login page', async () => {
    const { fixture, el, http, auth } = await setup();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const buttons = Array.from(el.querySelectorAll('button')) as HTMLButtonElement[];
    buttons.find((b) => b.textContent?.includes('Sign out'))!.click();
    fixture.detectChanges();

    http.expectOne('/api/auth/logout').flush(null, { status: 204, statusText: 'No Content' });
    expect(auth.status()).toBe('anonymous');
    expect(navigate).toHaveBeenCalledWith(['/login']);
  });
});
