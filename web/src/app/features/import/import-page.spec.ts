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
