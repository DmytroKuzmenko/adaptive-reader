import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { ImportPage } from './import-page';

function setup() {
  TestBed.configureTestingModule({
    providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
  });
  const fixture = TestBed.createComponent(ImportPage);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const http = TestBed.inject(HttpTestingController);
  const type = (selector: string, value: string) => {
    const input = el.querySelector(selector) as HTMLInputElement | HTMLTextAreaElement;
    input.value = value;
    input.dispatchEvent(new Event('input'));
  };
  const submit = () => {
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    fixture.detectChanges();
  };
  return { fixture, el, http, type, submit };
}

describe('ImportPage', () => {
  it('does not call the API when the text is blank', () => {
    const { fixture, el, http, type, submit } = setup();
    type('textarea', '  \n ');
    submit();
    fixture.detectChanges();

    http.expectNone('/api/documents');
    expect(el.textContent).toContain('Paste some text to import.');
  });

  it('posts the form and opens the new document', () => {
    const { http, type, submit } = setup();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    type('input[formControlName=title]', '  ');
    type('textarea', 'Hello there. Second one.');
    submit();

    const request = http.expectOne('/api/documents');
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ language: 'en', title: null, text: 'Hello there. Second one.' });
    request.flush({ id: 'new-id', title: 'Hello there. Second one.', language: 'en', sectionCount: 1, wordCount: 4 }, { status: 201, statusText: 'Created' });
    expect(navigate).toHaveBeenCalledWith(['/read', 'new-id']);
  });

  it('offers to open the existing document on a duplicate', () => {
    const { fixture, el, http, type, submit } = setup();
    type('textarea', 'Same text.');
    submit();
    http
      .expectOne('/api/documents')
      .flush(
        { title: 'dup', code: 'duplicate_document', documentId: 'existing-id' },
        { status: 409, statusText: 'Conflict' },
      );
    fixture.detectChanges();

    const link = el.querySelector('[role=alert] a') as HTMLAnchorElement;
    expect(el.querySelector('[role=alert]')?.textContent).toContain('already in your library');
    expect(link.getAttribute('href')).toBe('/read/existing-id');
  });

  it('shows the API message for a rejected text and allows another attempt', () => {
    const { fixture, el, http, type, submit } = setup();
    type('textarea', '# Only a heading');
    submit();
    http
      .expectOne('/api/documents')
      .flush({ title: 'Text contains no sentences.', code: 'no_sentences' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('Text contains no sentences.');
    expect((el.querySelector('button[type=submit]') as HTMLButtonElement).disabled).toBe(false);
  });
});

describe('ImportPage EPUB upload', () => {
  function chooseEpub(el: HTMLElement, fixture: { detectChanges(): void }, file: File) {
    const input = el.querySelector('input[type=file]') as HTMLInputElement;
    Object.defineProperty(input, 'files', { value: [file] });
    input.dispatchEvent(new Event('change'));
    fixture.detectChanges();
  }

  function epubMode() {
    const result = setup();
    const toggle = Array.from(result.el.querySelectorAll('mat-button-toggle button')).find((b) => b.textContent?.includes('EPUB')) as HTMLButtonElement;
    toggle.click();
    result.fixture.detectChanges();
    return result;
  }

  it('uploads the book as multipart with the CSRF header and opens it', () => {
    const { fixture, el, http, submit } = epubMode();
    const navigate = vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    chooseEpub(el, fixture, new File(['zip'], 'book.epub', { type: 'application/epub+zip' }));
    submit();

    const request = http.expectOne('/api/documents/epub');
    expect(request.request.method).toBe('POST');
    expect(request.request.headers.get('X-Requested-With')).toBe('XMLHttpRequest');
    const body = request.request.body as FormData;
    expect((body.get('file') as File).name).toBe('book.epub');
    expect(body.has('language')).toBe(false);
    expect(body.has('title')).toBe(false);
    request.flush({ id: 'book-id', title: 'Book', language: 'de', sectionCount: 3, wordCount: 100 }, { status: 201, statusText: 'Created' });
    expect(navigate).toHaveBeenCalledWith(['/read', 'book-id']);
  });

  it('requires a file and rejects files over 20 MB without calling the API', () => {
    const { fixture, el, http, submit } = epubMode();
    submit();
    expect(el.textContent).toContain('Choose an EPUB file.');

    const big = new File(['x'], 'big.epub');
    Object.defineProperty(big, 'size', { value: 20 * 1024 * 1024 + 1 });
    chooseEpub(el, fixture, big);
    submit();

    http.expectNone('/api/documents/epub');
    expect(el.textContent).toContain('larger than 20 MB');
  });

  it('asks for the language when the book does not declare German or English', () => {
    const { fixture, el, http, submit } = epubMode();
    chooseEpub(el, fixture, new File(['zip'], 'livre.epub'));
    submit();

    http
      .expectOne('/api/documents/epub')
      .flush({ code: 'invalid_language', title: 'x' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('Choose the language');
  });

  it('explains an unreadable book', () => {
    const { fixture, el, http, submit } = epubMode();
    chooseEpub(el, fixture, new File(['zip'], 'drm.epub'));
    submit();

    http.expectOne('/api/documents/epub').flush({ code: 'epub_invalid', title: 'x' }, { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('DRM');
  });
});

describe('ImportPage unsaved input', () => {
  it('reports pasted text as unsaved until the import succeeds', () => {
    const { fixture, http, type, submit } = setup();
    vi.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    const page = fixture.componentInstance;
    expect(page.hasUnsavedInput()).toBe(false);

    type('textarea', 'Ein Satz.');
    expect(page.hasUnsavedInput()).toBe(true);

    submit();
    http.expectOne('/api/documents').flush({ id: 'd', title: 'Ein Satz.', language: 'en', sectionCount: 1, wordCount: 2 }, { status: 201, statusText: 'Created' });
    expect(page.hasUnsavedInput()).toBe(false);
  });
});

