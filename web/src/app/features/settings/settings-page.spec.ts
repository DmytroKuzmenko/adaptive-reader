import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Session } from '../../core/auth/session';
import { SettingsPage } from './settings-page';

async function setup(language = 'en') {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
  });
  const fixture = TestBed.createComponent(SettingsPage);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();
  http.expectOne('/api/me').flush({ id: 'u', explanationLanguage: language });
  // The AI usage panel on the same page (MVP_SPEC S16).
  http.expectOne((r) => r.url === '/api/me/ai-usage').flush({ month: '2026-12', items: [], estimatedCostUsd: 0, costComplete: true });
  await fixture.whenStable();
  fixture.detectChanges();
  const select = (fixture.nativeElement as HTMLElement).querySelector('select') as HTMLSelectElement;
  return { fixture, http, select };
}

describe('SettingsPage', () => {
  it('shows the current explanation language', async () => {
    const { select } = await setup('ru');

    expect(select.value).toBe('ru');
  });

  it('keeps a language set elsewhere visible as an option', async () => {
    const { select } = await setup('pl');

    expect(select.value).toBe('pl');
  });

  it('saves a new language and updates the session', async () => {
    const { http, select } = await setup('en');
    select.value = 'ru';
    select.dispatchEvent(new Event('change'));

    const request = http.expectOne('/api/me/settings');
    expect(request.request.method).toBe('PUT');
    expect(request.request.body).toEqual({ explanationLanguage: 'ru' });
    request.flush({ id: 'u', explanationLanguage: 'ru' });

    expect(TestBed.inject(Session).me()?.explanationLanguage).toBe('ru');
  });
});
