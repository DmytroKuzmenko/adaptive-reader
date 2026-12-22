import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MATERIAL_ANIMATIONS } from '@angular/material/core';
import { Router, provideRouter } from '@angular/router';
import { VocabularyItem } from '../../core/api/api-types';
import { splitAround } from './highlight';
import { VocabularyItemPage } from './vocabulary-item-page';

const item: VocabularyItem = {
  id: 'i1',
  headword: 'gehen',
  language: 'de',
  status: 'Learning',
  createdAt: '2026-12-01T00:00:00Z',
  updatedAt: '2026-12-01T00:00:00Z',
  encounters: [
    { id: 'e2', surfaceForm: 'ging', sentenceText: 'Er ging nach Hause.', documentTitle: 'Buch', note: 'went', sentenceId: 's2', documentId: 'd1', sectionId: 'c1', createdAt: '2026-12-02T00:00:00Z' },
    { id: 'e1', surfaceForm: 'gehen', sentenceText: 'Wir gehen.', documentTitle: 'Gelöscht', note: null, sentenceId: null, documentId: null, sectionId: null, createdAt: '2026-12-01T00:00:00Z' },
  ],
};

async function setup() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([]), { provide: MATERIAL_ANIMATIONS, useValue: { animationsDisabled: true } }],
  });
  const fixture = TestBed.createComponent(VocabularyItemPage);
  fixture.componentRef.setInput('id', 'i1');
  fixture.detectChanges();
  const http = TestBed.inject(HttpTestingController);
  http.expectOne('/api/vocabulary/i1').flush(item);
  await fixture.whenStable();
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const click = async (label: string, root: ParentNode = el) => {
    Array.from(root.querySelectorAll<HTMLElement>('button, a')).find((b) => b.textContent?.includes(label) || b.getAttribute('aria-label') === label)!.click();
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  const overlay = () => document.querySelector('.cdk-overlay-container') as HTMLElement;
  return { fixture, el, http, click, overlay };
}

describe('VocabularyItemPage (MVP_SPEC S11)', () => {
  it('shows every encounter with the surface form marked and a reader link only while the document exists', async () => {
    const { el } = await setup();

    expect(Array.from(el.querySelectorAll('mark')).map((m) => m.textContent)).toEqual(['ging', 'gehen']);
    const links = Array.from(el.querySelectorAll<HTMLAnchorElement>('a')).filter((a) => a.textContent?.includes('Open in reader'));
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['/read/d1/c1#s2']);
    expect(el.textContent).toContain('(document deleted)');
  });

  it('changes the status', async () => {
    const { el, http, click } = await setup();
    await click('Known', el.querySelector('mat-button-toggle-group')!);

    const request = http.expectOne('/api/vocabulary/i1');
    expect(request.request.method).toBe('PATCH');
    expect(request.request.body).toEqual({ status: 'Known' });
  });

  it('explains a headword collision and links to the other item', async () => {
    const { fixture, el, http, click } = await setup();
    await click('Edit headword');
    const input = el.querySelector<HTMLInputElement>('input[formcontrolname=headword]')!;
    input.value = 'Haus';
    input.dispatchEvent(new Event('input'));
    el.querySelector<HTMLFormElement>('.headword-form')!.dispatchEvent(new Event('submit'));

    const request = http.expectOne('/api/vocabulary/i1');
    expect(request.request.body).toEqual({ headword: 'Haus' });
    request.flush({ code: 'headword_taken', title: '“Haus” is already in your vocabulary.', vocabularyItemId: 'other' }, { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('already in your vocabulary');
    expect(el.querySelector('[role=alert] a')?.getAttribute('href')).toBe('/vocabulary/other');
  });

  it('edits a note', async () => {
    const { fixture, el, http, click } = await setup();
    await click('Edit note');
    const textarea = el.querySelector<HTMLTextAreaElement>('.note-form textarea')!;
    expect(textarea.value).toBe('went');
    textarea.value = 'went home';
    textarea.dispatchEvent(new Event('input'));
    el.querySelector<HTMLFormElement>('.note-form')!.dispatchEvent(new Event('submit'));

    const request = http.expectOne('/api/vocabulary/i1/encounters/e2');
    expect(request.request.body).toEqual({ note: 'went home' });
    request.flush({ ...item.encounters[0], note: 'went home' });
    fixture.detectChanges();

    expect(el.querySelector('.note')?.textContent).toBe('went home');
  });

  it('deletes an encounter after confirmation and keeps the item', async () => {
    const { el, http, click, overlay } = await setup();
    await click('Delete encounter: Wir gehen.');
    await click('Delete', overlay().querySelector('mat-dialog-actions')!);

    http.expectOne((r) => r.method === 'DELETE' && r.url === '/api/vocabulary/i1/encounters/e1').flush(null, { status: 204, statusText: 'No Content' });
    await vi.waitFor(() => expect(el.querySelectorAll('.encounter').length).toBe(1));
  });

  it('deletes the item after confirmation and returns to the list', async () => {
    const { http, click, overlay } = await setup();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    await click('Delete item');
    await click('Delete', overlay().querySelector('mat-dialog-actions')!);

    http.expectOne((r) => r.method === 'DELETE' && r.url === '/api/vocabulary/i1').flush(null, { status: 204, statusText: 'No Content' });
    await vi.waitFor(() => expect(navigate).toHaveBeenCalledWith(['/vocabulary']));
  });
});

describe('splitAround', () => {
  it('splits around the first occurrence', () => {
    expect(splitAround('Er ging, ging weg.', 'ging')).toEqual({ before: 'Er ', match: 'ging', after: ', ging weg.' });
  });

  it('keeps the whole sentence when the form is missing', () => {
    expect(splitAround('Er kam.', 'ging')).toEqual({ before: 'Er kam.', match: '', after: '' });
  });
});
