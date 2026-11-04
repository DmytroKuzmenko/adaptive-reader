import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { DocumentSummary } from '../../core/api/api-types';
import { LibraryPage } from './library-page';

const doc: DocumentSummary = {
  id: '11111111-1111-1111-1111-111111111111',
  title: 'Der kleine Hafen',
  language: 'de',
  wordCount: 1234,
  sectionCount: 3,
  createdAt: '2026-11-04T00:00:00Z',
};

async function render() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
  });
  const fixture = TestBed.createComponent(LibraryPage);
  const http = TestBed.inject(HttpTestingController);
  fixture.detectChanges();
  return { fixture, http, el: fixture.nativeElement as HTMLElement };
}

describe('LibraryPage', () => {
  it('lists documents with language and word count', async () => {
    const { fixture, http, el } = await render();
    http.expectOne('/api/documents').flush([doc]);
    await fixture.whenStable();
    fixture.detectChanges();

    const link = el.querySelector('a.doc') as HTMLAnchorElement;
    expect(link.textContent).toContain('Der kleine Hafen');
    expect(link.textContent).toContain('Deutsch');
    expect(link.textContent).toContain('1,234 words');
    expect(link.getAttribute('href')).toBe(`/read/${doc.id}`);
  });

  it('shows an empty state', async () => {
    const { fixture, http, el } = await render();
    http.expectOne('/api/documents').flush([]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.textContent).toContain('Your library is empty.');
  });

  it('shows the mapped error and retries', async () => {
    const { fixture, http, el } = await render();
    http
      .expectOne('/api/documents')
      .flush({ title: 'Database unavailable.', code: 'database_unavailable' }, { status: 503, statusText: 'x' });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('[role=alert]')?.textContent).toContain('temporarily unavailable');

    (el.querySelector('[role=alert] button') as HTMLButtonElement).click();
    fixture.detectChanges();
    http.expectOne('/api/documents').flush([doc]);
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('a.doc')).not.toBeNull();
  });
});
