import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { ActivatedRoute, Router, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { DocumentDetail, Section } from '../../core/api/api-types';
import { ReaderPage } from './reader-page';

const docId = '11111111-1111-1111-1111-111111111111';
const detail: DocumentDetail = {
  id: docId,
  title: 'Sample',
  language: 'en',
  wordCount: 10,
  createdAt: '2026-11-04T00:00:00Z',
  progress: null,
  sections: [
    { id: 's0', order: 0, title: 'One', sentenceCount: 2 },
    { id: 's1', order: 1, title: 'Two', sentenceCount: 1 },
  ],
};
const section0: Section = {
  id: 's0',
  documentId: docId,
  order: 0,
  title: 'One',
  previousSectionId: null,
  nextSectionId: 's1',
  sentences: [
    { id: 'a', order: 0, paragraphIndex: 0, text: 'First sentence.' },
    { id: 'b', order: 1, paragraphIndex: 0, text: 'Second sentence.' },
    { id: 'c', order: 2, paragraphIndex: 1, text: 'Other paragraph.' },
  ],
  encounters: [],
};

function setup(sectionId?: string) {
  window.scrollTo = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      provideRouter([]),
      // jsdom fires no animation events, so sheets and dialogs would never finish closing.
      { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } },
    ],
  });
  const http = TestBed.inject(HttpTestingController);
  const fixture = TestBed.createComponent(ReaderPage);
  fixture.componentRef.setInput('documentId', docId);
  if (sectionId) fixture.componentRef.setInput('sectionId', sectionId);
  fixture.detectChanges();
  return { fixture, http, el: fixture.nativeElement as HTMLElement };
}

const section1: Section = {
  id: 's1',
  documentId: docId,
  order: 1,
  title: 'Two',
  previousSectionId: 's0',
  nextSectionId: null,
  sentences: [{ id: 'd', order: 0, paragraphIndex: 0, text: 'Last one.' }],
  encounters: [],
};

describe('ReaderPage', () => {
  it('reports the first sentence immediately when a section without saved progress opens', async () => {
    const { fixture, http } = setup('s0');
    http.expectOne(`/api/documents/${docId}`).flush(detail);
    http.expectOne(`/api/documents/${docId}/sections/s0`).flush(section0);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();

    const put = http.expectOne(`/api/documents/${docId}/progress`);
    expect(put.request.method).toBe('PUT');
    expect(put.request.body).toEqual({ sectionId: 's0', sentenceId: 'a' });
  });

  it('restores and reports the saved sentence in the saved section', async () => {
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;
    const { fixture, http } = setup('s0');
    http
      .expectOne(`/api/documents/${docId}`)
      .flush({ ...detail, progress: { sectionId: 's0', sentenceId: 'c', percent: 50, updatedAt: '2026-11-05T00:00:00Z' } });
    http.expectOne(`/api/documents/${docId}/sections/s0`).flush(section0);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(scrollIntoView).toHaveBeenCalledTimes(1);
    const put = http.expectOne(`/api/documents/${docId}/progress`);
    expect(put.request.body).toEqual({ sectionId: 's0', sentenceId: 'c' });
  });

  it('starts at the first sentence of a section other than the saved one', async () => {
    const { fixture, http } = setup('s1');
    http
      .expectOne(`/api/documents/${docId}`)
      .flush({ ...detail, progress: { sectionId: 's0', sentenceId: 'c', percent: 50, updatedAt: '2026-11-05T00:00:00Z' } });
    http.expectOne(`/api/documents/${docId}/sections/s1`).flush(section1);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(window.scrollTo).toHaveBeenCalledWith({ top: 0 });
    expect(http.expectOne(`/api/documents/${docId}/progress`).request.body).toEqual({ sectionId: 's1', sentenceId: 'd' });
  });

  it('opens the saved section when the URL has no section', async () => {
    const { fixture, http } = setup();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    http
      .expectOne(`/api/documents/${docId}`)
      .flush({ ...detail, progress: { sectionId: 's1', sentenceId: 'd', percent: 100, updatedAt: '2026-11-05T00:00:00Z' } });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledWith(['/read', docId, 's1'], { replaceUrl: true });
  });

  it('renders paragraphs and sentences and links to the next section', async () => {
    const { fixture, http, el } = setup('s0');
    http.expectOne(`/api/documents/${docId}`).flush(detail);
    http.expectOne(`/api/documents/${docId}/sections/s0`).flush(section0);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.querySelectorAll('article p').length).toBe(2);
    expect(el.querySelectorAll('.sentence').length).toBe(3);
    expect(el.querySelector('article p')?.textContent?.trim()).toBe('First sentence. Second sentence.');
    const next = el.querySelector('nav.pager a') as HTMLAnchorElement;
    expect(next.getAttribute('href')).toBe(`/read/${docId}/s1`);
    expect(el.querySelector('.title')?.textContent).toBe('Sample');
  });

  it('opens the first section when the URL has none', async () => {
    const { fixture, http } = setup();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    http.expectOne(`/api/documents/${docId}`).flush(detail);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(navigate).toHaveBeenCalledWith(['/read', docId, 's0'], { replaceUrl: true });
  });

  it('shows a not-found message with a way back', async () => {
    const { fixture, http, el } = setup('s0');
    http
      .expectOne(`/api/documents/${docId}`)
      .flush({ title: 'Document not found.', code: 'document_not_found' }, { status: 404, statusText: 'x' });
    http
      .expectOne(`/api/documents/${docId}/sections/s0`)
      .flush({ title: 'Document not found.', code: 'document_not_found' }, { status: 404, statusText: 'x' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[role=alert]')?.textContent).toContain('not found');
    expect(el.querySelector('[role=alert] a')?.getAttribute('href')).toBe('/library');
  });
});

describe('ReaderPage vocabulary (MVP_SPEC S9–S11)', () => {
  const vocabSection: Section = {
    ...section0,
    sentences: [{ id: 'a', order: 0, paragraphIndex: 0, text: 'Der Hund ging nach Hause.' }],
    encounters: [{ sentenceId: 'a', surfaceForm: 'Hund', vocabularyItemId: 'item-1' }],
  };

  async function open() {
    const result = setup('s0');
    result.http.expectOne(`/api/documents/${docId}`).flush({ ...detail, language: 'de' });
    result.http.expectOne(`/api/documents/${docId}/sections/s0`).flush(vocabSection);
    await result.fixture.whenStable();
    result.fixture.detectChanges();
    result.http.match(`/api/documents/${docId}/progress`);
    return result;
  }

  const token = (el: HTMLElement, text: string) =>
    Array.from(el.querySelectorAll<HTMLElement>('.w')).find((w) => w.textContent === text)!;
  const overlay = () => document.querySelector('.cdk-overlay-container') as HTMLElement;
  const button = (label: string) =>
    Array.from(overlay().querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.includes(label))!;

  it('underlines surface forms saved from the sentence', async () => {
    const { el } = await open();

    expect(token(el, 'Hund').classList).toContain('saved');
    expect(token(el, 'ging').classList).not.toContain('saved');
  });

  it('saves a tapped word with the confirmed headword and marks it', async () => {
    const { fixture, el, http } = await open();
    token(el, 'ging').click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(el.querySelector('.sentence.selected')).not.toBeNull();
    button('Save to Learning').click();
    // The sheet closes with an animation; the dialog opens after it is dismissed.
    const headword = await vi.waitFor(() => {
      fixture.detectChanges();
      const input = overlay().querySelector<HTMLInputElement>('input[formcontrolname=headword]');
      if (!input) throw new Error('dialog not open yet');
      return input;
    });
    expect(headword.value).toBe('ging');
    headword.value = 'gehen';
    headword.dispatchEvent(new Event('input'));
    overlay().querySelector<HTMLFormElement>('form')!.dispatchEvent(new Event('submit'));
    const request = await vi.waitFor(() => http.expectOne('/api/vocabulary'));
    expect(request.request.body).toEqual({ language: 'de', headword: 'gehen', surfaceForm: 'ging', sentenceId: 'a', note: null });
    request.flush({ item: { id: 'item-2', headword: 'gehen', language: 'de', status: 'Learning', encounterCount: 1 }, encounterId: 'e', created: true });
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(token(el, 'ging').classList).toContain('saved');
    expect(el.querySelector('.sentence.selected')).toBeNull();
  });

  it('shows Saved for an already saved form and opens its vocabulary item', async () => {
    const { fixture, el } = await open();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    token(el, 'Hund').click();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(button('Save to Learning')).toBeUndefined();
    button('Saved').click();
    await vi.waitFor(() => expect(navigate).toHaveBeenCalledWith(['/vocabulary', 'item-1']));
  });
});

describe('ReaderPage jump to a sentence (MVP_SPEC S11)', () => {
  it('scrolls to the sentence in the fragment and reports it as the position', async () => {
    const scrollIntoView = vi.fn();
    Element.prototype.scrollIntoView = scrollIntoView;
    window.scrollTo = vi.fn();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideRouter([]),
        { provide: ActivatedRoute, useValue: { fragment: of('c') } },
      ],
    });
    const http = TestBed.inject(HttpTestingController);
    const fixture = TestBed.createComponent(ReaderPage);
    fixture.componentRef.setInput('documentId', docId);
    fixture.componentRef.setInput('sectionId', 's0');
    fixture.detectChanges();
    http
      .expectOne(`/api/documents/${docId}`)
      .flush({ ...detail, progress: { sectionId: 's0', sentenceId: 'a', percent: 0, updatedAt: '2026-11-05T00:00:00Z' } });
    http.expectOne(`/api/documents/${docId}/sections/s0`).flush(section0);
    await fixture.whenStable();
    fixture.detectChanges();
    await fixture.whenStable();

    expect(http.expectOne(`/api/documents/${docId}/progress`).request.body).toEqual({ sectionId: 's0', sentenceId: 'c' });
    const target = (fixture.nativeElement as HTMLElement).querySelector('[data-sentence-id="c"]')!;
    expect(target.classList).toContain('jump');
    expect(scrollIntoView).toHaveBeenCalledWith({ block: 'center' });
  });
});

describe('ReaderPage keyboard and demo (Slice 12)', () => {
  async function opened() {
    const result = setup('s0');
    result.http.expectOne(`/api/documents/${docId}`).flush(detail);
    result.http.expectOne(`/api/documents/${docId}/sections/s0`).flush(section0);
    await result.fixture.whenStable();
    result.fixture.detectChanges();
    return result;
  }

  const press = (key: string, target: EventTarget = document.body) =>
    target.dispatchEvent(new KeyboardEvent('keydown', { key, bubbles: true }));

  it('moves to the next section with the right arrow, and not from a text field', async () => {
    const { http } = await opened();
    http.match(`/api/documents/${docId}/progress`);
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);

    const input = document.createElement('input');
    document.body.append(input);
    press('ArrowRight', input);
    expect(navigate).not.toHaveBeenCalled();

    press('ArrowLeft'); // no previous section
    press('ArrowRight');
    expect(navigate).toHaveBeenCalledExactlyOnceWith(['/read', docId, 's1']);
    input.remove();
  });

  it('sends no reading progress in the demo', async () => {
    const { DemoMode } = await import('../../core/demo/demo-mode');
    const result = setup('s0');
    const demo = TestBed.inject(DemoMode);
    demo.load().subscribe();
    result.http.expectOne('/api/demo').flush({ enabled: true, repositoryUrl: null });
    result.http.expectOne(`/api/documents/${docId}`).flush(detail);
    result.http.expectOne(`/api/documents/${docId}/sections/s0`).flush(section0);
    await result.fixture.whenStable();
    result.fixture.detectChanges();
    await result.fixture.whenStable();

    result.http.expectNone(`/api/documents/${docId}/progress`);
  });
});

