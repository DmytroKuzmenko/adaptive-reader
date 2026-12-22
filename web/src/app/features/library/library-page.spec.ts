import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { MatDialog } from '@angular/material/dialog';
import { of } from 'rxjs';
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
  progress: null,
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

  it('deletes only after confirmation and reloads the list', async () => {
    const { fixture, http } = await render();
    http.expectOne('/api/documents').flush([doc]);
    await fixture.whenStable();
    fixture.detectChanges();
    const dialog = TestBed.inject(MatDialog);
    const open = vi.spyOn(dialog, 'open');

    open.mockReturnValueOnce({ afterClosed: () => of(false) } as never);
    (fixture.componentInstance as unknown as { delete(d: DocumentSummary): void }).delete(doc);
    http.expectNone(`/api/documents/${doc.id}`);

    open.mockReturnValueOnce({ afterClosed: () => of(true) } as never);
    (fixture.componentInstance as unknown as { delete(d: DocumentSummary): void }).delete(doc);
    const request = http.expectOne(`/api/documents/${doc.id}`);
    expect(request.request.method).toBe('DELETE');
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    http.expectOne('/api/documents').flush([]);
  });

  it('renames through the API and reloads the list', async () => {
    const { fixture, http } = await render();
    http.expectOne('/api/documents').flush([doc]);
    await fixture.whenStable();
    fixture.detectChanges();
    vi.spyOn(TestBed.inject(MatDialog), 'open').mockReturnValue({ afterClosed: () => of('New name') } as never);

    (fixture.componentInstance as unknown as { rename(d: DocumentSummary): void }).rename(doc);
    const request = http.expectOne(`/api/documents/${doc.id}`);
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({ title: 'New name' });
    request.flush({ ...doc, title: 'New name' });
    fixture.detectChanges();
    http.expectOne('/api/documents').flush([{ ...doc, title: 'New name' }]);
  });

  it('shows the percentage and a Continue link only for documents that were read', async () => {
    const { fixture, http, el } = await render();
    const read = { ...doc, id: 'read-id', progress: { percent: 42, updatedAt: '2026-11-05T00:00:00Z' } };
    http.expectOne('/api/documents').flush([read, { ...doc, id: 'new-id', title: 'Unread' }]);
    await fixture.whenStable();
    fixture.detectChanges();

    const rows = el.querySelectorAll('li.row');
    expect(rows[0].textContent).toContain('42%');
    expect(rows[0].querySelector('a.continue')?.getAttribute('href')).toBe('/read/read-id');
    expect(rows[1].textContent).not.toContain('%');
    expect(rows[1].querySelector('a.continue')).toBeNull();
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

describe('LibraryPage in the demo (MVP_SPEC S17)', () => {
  it('hides adding, renaming, and deleting', async () => {
    const { DemoMode } = await import('../../core/demo/demo-mode');
    const { fixture, http, el } = await render();
    TestBed.inject(DemoMode).load().subscribe();
    http.expectOne('/api/demo').flush({ enabled: true, repositoryUrl: null });
    http.expectOne('/api/documents').flush([doc]);
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.textContent).not.toContain('Add text');
    expect(el.querySelector(`[aria-label="Actions for ${doc.title}"]`)).toBeNull();
    expect(el.querySelector('a.doc')).not.toBeNull();
  });

  it('shows placeholders while the documents load', async () => {
    const { el } = await render();

    expect(el.querySelectorAll('.skeleton').length).toBeGreaterThan(0);
  });
});

