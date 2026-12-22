import { HttpEventType, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, TestRequest, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { MAT_BOTTOM_SHEET_DATA, MatBottomSheetRef } from '@angular/material/bottom-sheet';
import { Explanation } from '../../core/api/api-types';
import { SpeechPlayer } from '../../core/speech/speech-player';
import { DEMO_NOT_STORED_MESSAGE, SelectionSheet, SelectionSheetData } from './selection-sheet';

const explanation: Explanation = {
  id: 'x1',
  kind: 'word',
  selectedText: 'ging',
  headword: 'gehen',
  partOfSpeech: 'verb',
  meaningInContext: 'шёл домой',
  translation: 'шёл',
  targetLanguageExplanation: null,
  grammarNote: 'Präteritum',
  provider: 'openai',
  model: 'gpt-fixture',
  promptVersion: 'v1',
  cached: true,
  createdAt: '2026-12-10T00:00:00Z',
};

function setup(overrides: Partial<SelectionSheetData> = {}) {
  const dismiss = vi.fn();
  TestBed.configureTestingModule({
    providers: [
      provideHttpClient(),
      provideHttpClientTesting(),
      {
        provide: MAT_BOTTOM_SHEET_DATA,
        useValue: {
          sentenceId: 's1',
          sentenceText: 'Er ging nach Hause.',
          text: 'ging',
          kind: 'word',
          canSave: true,
          explanations: true,
          speech: false,
          targetLanguage: 'de',
          ...overrides,
        } satisfies SelectionSheetData,
      },
      { provide: MatBottomSheetRef, useValue: { dismiss } },
    ],
  });
  const fixture = TestBed.createComponent(SelectionSheet);
  fixture.detectChanges();
  const el = fixture.nativeElement as HTMLElement;
  const http = TestBed.inject(HttpTestingController);
  const click = (label: string) => {
    Array.from(el.querySelectorAll('button'))
      .find((b) => b.textContent?.includes(label))!
      .click();
    fixture.detectChanges();
  };
  const progress = (request: TestRequest, text: string) => {
    request.event({ type: HttpEventType.DownloadProgress, loaded: text.length, partialText: text });
    fixture.detectChanges();
  };
  const terms = () => Array.from(el.querySelectorAll('dt')).map((d) => d.textContent?.trim());
  return { fixture, el, http, click, progress, terms, dismiss };
}

const sse = (event: string, data: unknown) => `event: ${event}\ndata: ${JSON.stringify(data)}\n\n`;

describe('SelectionSheet explanations (MVP_SPEC S12)', () => {
  it('shows fields as they arrive, restarts on reset, and ends with the stored result', () => {
    const { el, http, click, progress, terms } = setup();
    click('Explain');

    const request = http.expectOne('/api/explanations/stream');
    expect(request.request.body).toEqual({ sentenceId: 's1', selectedText: 'ging', kind: 'word', regenerate: false });

    let text = sse('field', { name: 'headword', value: 'gehen' });
    progress(request, text + 'event: field\ndata: {"name":"partOf');
    expect(terms()).toEqual(['Headword']);

    text += sse('reset', {});
    progress(request, text);
    expect(terms()).toEqual([]);

    text += sse('field', { name: 'meaningInContext', value: 'шёл домой' }) + sse('done', explanation);
    progress(request, text);
    request.flush(text);

    expect(terms()).toEqual(['Headword', 'Part of speech', 'Meaning here', 'Translation', 'Grammar']);
    expect(el.querySelector('.badge')?.textContent).toContain('cached');
    expect(el.querySelector('.model')?.textContent).toContain('gpt-fixture · v1');
  });

  it('shows the error with Retry and asks again', () => {
    const { el, http, click, fixture } = setup();
    click('Explain');
    http.expectOne('/api/explanations/stream').flush(sse('error', { code: 'explanation_unavailable', message: 'The explanation service is unavailable. Try again.' }));
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('unavailable');
    click('Retry');
    http.expectOne('/api/explanations/stream');
  });

  it('maps a ProblemDetails response of the stream endpoint to its message', () => {
    const { el, http, click, fixture } = setup();
    click('Explain');
    http
      .expectOne('/api/explanations/stream')
      .flush(JSON.stringify({ code: 'explanation_unavailable', title: 'x' }), { status: 503, statusText: 'Unavailable' });
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain('Retry');
  });

  it('regenerates on request', () => {
    const { http, click, fixture } = setup();
    click('Explain');
    http.expectOne('/api/explanations/stream').flush(sse('done', explanation));
    fixture.detectChanges();
    click('Regenerate');

    expect(http.expectOne('/api/explanations/stream').request.body.regenerate).toBe(true);
  });

  it('prefills the save with the suggested headword and the meaning', () => {
    const { http, click, dismiss } = setup();
    click('Explain');
    http.expectOne('/api/explanations/stream').flush(sse('done', explanation));
    click('Save to Learning');

    expect(dismiss).toHaveBeenCalledWith({ action: 'save', headword: 'gehen', note: 'шёл домой' });
  });

  it('saves without prefill before any explanation', () => {
    const { click, dismiss } = setup();
    click('Save to Learning');

    expect(dismiss).toHaveBeenCalledWith({ action: 'save' });
  });

  it('Sentence selects and explains the whole sentence, and a sentence cannot be saved', () => {
    const { el, http, click } = setup();
    click('Sentence');

    expect(http.expectOne('/api/explanations/stream').request.body).toEqual({
      sentenceId: 's1',
      selectedText: 'Er ging nach Hause.',
      kind: 'sentence',
      regenerate: false,
    });
    expect(el.querySelector('.selected')?.textContent).toBe('Er ging nach Hause.');
    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.includes('Save'))).toBe(false);
  });

  it('hides Explain when the feature is off', () => {
    const { el } = setup({ explanations: false });

    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.includes('Explain'))).toBe(false);
  });
});

describe('SelectionSheet Listen (MVP_SPEC S13)', () => {
  function withSpeech(play: () => Promise<void>) {
    const player = { play: vi.fn(play), stop: vi.fn(), setRate: vi.fn(), rate: () => 1 };
    TestBed.overrideProvider(SpeechPlayer, { useValue: player });
    return player;
  }

  it('is hidden when speech is unavailable', () => {
    const { el } = setup({ speech: false });

    expect(el.querySelector('button[aria-label=Listen]')).toBeNull();
  });

  it('plays the selection, shows the loading state, and plays the whole sentence after Sentence', async () => {
    let finish!: () => void;
    const player = withSpeech(() => new Promise<void>((resolve) => (finish = resolve)));
    const { el, fixture, click } = setup({ speech: true, explanations: false });

    click('Listen');
    expect(player.play).toHaveBeenCalledWith('de', 'ging');
    expect(el.querySelector('mat-progress-spinner')).not.toBeNull();
    finish();
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.querySelector('mat-progress-spinner')).toBeNull();

    click('Sentence');
    click('Listen');
    expect(player.play).toHaveBeenLastCalledWith('de', 'Er ging nach Hause.');
  });

  it('shows why playback failed', async () => {
    withSpeech(() => Promise.reject(new Error('no audio')));
    const { el, fixture, click } = setup({ speech: true });

    click('Listen');
    await fixture.whenStable();
    fixture.detectChanges();

    expect(el.querySelector('.speech [role=alert]')?.textContent).toContain('Something went wrong');
  });

  it('stops the audio when the sheet closes', () => {
    const player = withSpeech(() => Promise.resolve());
    const { click } = setup({ speech: true });

    click('Close');

    expect(player.stop).toHaveBeenCalled();
  });
});

describe('SelectionSheet in the demo (MVP_SPEC S17)', () => {
  it('explains a missing stored explanation instead of offering a retry', () => {
    const { el, http, click, fixture } = setup({ demo: true });
    click('Explain');
    http.expectOne('/api/explanations/stream').flush(sse('error', { code: 'explanation_unavailable', message: 'The explanation service is unavailable. Try again.' }));
    fixture.detectChanges();

    expect(el.querySelector('[role=alert]')?.textContent).toContain(DEMO_NOT_STORED_MESSAGE);
    expect(Array.from(el.querySelectorAll('button')).some((b) => b.textContent?.includes('Retry'))).toBe(false);
  });
});

