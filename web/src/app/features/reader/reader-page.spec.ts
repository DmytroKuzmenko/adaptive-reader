import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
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
};

function setup(sectionId?: string) {
  window.scrollTo = vi.fn();
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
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
