import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { VocabularyListItem, VocabularyPage } from '../../core/api/api-types';
import { SEARCH_DEBOUNCE_MS, VocabularyListPage } from './vocabulary-list-page';

const item = (id: string, headword: string, extra: Partial<VocabularyListItem> = {}): VocabularyListItem => ({
  id,
  headword,
  language: 'de',
  status: 'Learning',
  encounterCount: 1,
  createdAt: '2026-12-01T00:00:00Z',
  latestNote: null,
  latestSentenceText: `Ein Satz mit ${headword}.`,
  ...extra,
});

const page = (items: VocabularyListItem[], total = items.length, number = 1): VocabularyPage => ({ items, page: number, pageSize: 50, total });

function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
  const fixture = TestBed.createComponent(VocabularyListPage);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const http = TestBed.inject(HttpTestingController);
  const next = () => http.expectOne((r) => r.url === '/api/vocabulary');
  const flush = (request: TestRequest, body: VocabularyPage) => {
    request.flush(body);
    fixture.detectChanges();
  };
  const toggle = (label: string) => {
    Array.from(el.querySelectorAll<HTMLButtonElement>('mat-button-toggle button')).find((b) => b.textContent?.trim() === label)!.click();
    fixture.detectChanges();
  };
  const headwords = () => Array.from(el.querySelectorAll('.headword')).map((h) => h.firstChild?.textContent?.trim());
  return { fixture, el, http, next, flush, toggle, headwords };
}

describe('VocabularyListPage (MVP_SPEC S11)', () => {
  it('loads the first page and shows headword, note, sentence, and count', () => {
    const { el, next, flush, headwords } = setup();
    const request = next();
    expect(request.request.params.keys()).toEqual(['page', 'pageSize']);

    flush(request, page([item('1', 'gehen', { latestNote: 'to go', encounterCount: 2, status: 'Known' }), item('2', 'Haus')]));

    expect(headwords()).toEqual(['gehen', 'Haus']);
    expect(el.textContent).toContain('to go');
    expect(el.textContent).toContain('2 encounters');
    expect(el.querySelector('.known')).not.toBeNull();
    expect(el.querySelector('a.item')?.getAttribute('href')).toBe('/vocabulary/1');
  });

  it('sends the language and status filters', () => {
    const { next, flush, toggle } = setup();
    flush(next(), page([]));

    toggle('Deutsch');
    flush(next(), page([]));
    toggle('Known');
    const request = next();

    expect(request.request.params.get('language')).toBe('de');
    expect(request.request.params.get('status')).toBe('Known');
  });

  it('debounces the search box', () => {
    vi.useFakeTimers();
    try {
      const { el, http, next, flush, fixture } = setup();
      flush(next(), page([]));
      const input = el.querySelector('input[type=search]') as HTMLInputElement;
      for (const value of ['h', 'ha', 'hau']) {
        input.value = value;
        input.dispatchEvent(new Event('input'));
      }
      http.expectNone((r) => r.url === '/api/vocabulary');

      vi.advanceTimersByTime(SEARCH_DEBOUNCE_MS);
      fixture.detectChanges();

      expect(next().request.params.get('search')).toBe('hau');
    } finally {
      vi.useRealTimers();
    }
  });

  it('appends the next page with Load more and hides it at the end', () => {
    const { el, next, flush, headwords } = setup();
    flush(next(), page([item('1', 'a')], 2));

    (el.querySelector('.more button') as HTMLButtonElement).click();
    const request = next();
    expect(request.request.params.get('page')).toBe('2');
    flush(request, page([item('2', 'b')], 2, 2));

    expect(headwords()).toEqual(['a', 'b']);
    expect(el.querySelector('.more')).toBeNull();
  });

  it('ignores an answer for a filter that was already replaced', () => {
    const { next, flush, toggle, headwords } = setup();
    const first = next();
    toggle('English');
    const second = next();

    flush(second, page([item('2', 'house', { language: 'en' })]));
    flush(first, page([item('1', 'Haus')]));

    expect(headwords()).toEqual(['house']);
  });

  it('explains an empty vocabulary', () => {
    const { el, next, flush } = setup();
    flush(next(), page([]));

    expect(el.textContent).toContain('Save to Learning');
  });
});
