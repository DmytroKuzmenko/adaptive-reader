import { Component, DestroyRef, computed, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MAT_BOTTOM_SHEET_DATA, MatBottomSheetRef } from '@angular/material/bottom-sheet';
import { MatIconModule } from '@angular/material/icon';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatProgressSpinnerModule } from '@angular/material/progress-spinner';
import { Subscription } from 'rxjs';
import { Explanation, ExplanationKind } from '../../core/api/api-types';
import { ExplanationsApi } from '../../core/api/explanations-api';
import { toAppError } from '../../core/errors/problem-details';
import { SPEECH_RATES, SpeechPlayer, SpeechRate } from '../../core/speech/speech-player';

export interface SelectionSheetData {
  sentenceId: string;
  sentenceText: string;
  text: string;
  kind: 'word' | 'phrase';
  /** The vocabulary item when the selection equals a surface form already saved from this sentence. */
  savedItemId?: string;
  /** Words and phrases with a letter can be saved (MVP_SPEC edge cases). */
  canSave: boolean;
  /** `features.explanations` from `GET /api/me` (MVP_SPEC S15). */
  explanations: boolean;
  /** `features.speech` from `GET /api/me` (MVP_SPEC S15). */
  speech: boolean;
  /** For the label of the simple paraphrase, e.g. "Auf Deutsch". */
  targetLanguage: string;
  /** The public demo answers only from storage (MVP_SPEC S17): a miss is explained, not offered for retry. */
  demo?: boolean;
}

/**
 * Saving, optionally prefilled from the explanation (only an explicit save copies AI output, ARCHITECTURE §5), or
 * opening the vocabulary item the selection is already saved as (MVP_SPEC S9).
 */
export type SelectionSheetResult = { action: 'save'; headword?: string; note?: string } | { action: 'open'; itemId: string };

interface Row {
  name: string;
  label: string;
  value: string;
}

type ExplanationState =
  | { status: 'idle' }
  | { status: 'streaming'; fields: Record<string, string | null> }
  | { status: 'done'; explanation: Explanation }
  | { status: 'error'; message: string; retry: boolean };

export const DEMO_NOT_STORED_MESSAGE = 'In the demo, explanations and audio exist only for the underlined words.';

/**
 * The action sheet for a selection (MVP_SPEC S9, S12): explain the selection or its whole sentence, with the fields
 * appearing as the model writes them; save words and phrases. *Listen* arrives with Slice 11.
 */
@Component({
  selector: 'app-selection-sheet',
  imports: [MatButtonModule, MatButtonToggleModule, MatIconModule, MatProgressBarModule, MatProgressSpinnerModule],
  templateUrl: './selection-sheet.html',
  styleUrl: './selection-sheet.scss',
})
export class SelectionSheet {
  protected readonly data = inject<SelectionSheetData>(MAT_BOTTOM_SHEET_DATA);
  private readonly ref = inject<MatBottomSheetRef<SelectionSheet, SelectionSheetResult>>(MatBottomSheetRef);
  private readonly api = inject(ExplanationsApi);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly player = inject(SpeechPlayer);
  protected readonly rates = SPEECH_RATES;

  /** *Listen* is fetching or starting the clip (MVP_SPEC S13: loading state). */
  protected readonly listening = signal(false);
  protected readonly listenError = signal<string | undefined>(undefined);

  protected readonly selection = signal<{ text: string; kind: ExplanationKind }>({ text: this.data.text, kind: this.data.kind });
  protected readonly state = signal<ExplanationState>({ status: 'idle' });
  private running?: Subscription;

  protected readonly isSentence = computed(() => this.selection().kind === 'sentence');

  protected readonly rows = computed<Row[]>(() => {
    const state = this.state();
    const values: Record<string, unknown> =
      state.status === 'done' ? { ...state.explanation } : state.status === 'streaming' ? state.fields : {};
    const labels: [string, string][] = [
      ['headword', 'Headword'],
      ['partOfSpeech', 'Part of speech'],
      ['meaningInContext', 'Meaning here'],
      ['translation', 'Translation'],
      ['targetLanguageExplanation', this.data.targetLanguage === 'de' ? 'Auf Deutsch' : 'In simple English'],
      ['grammarNote', 'Grammar'],
    ];
    return labels.flatMap(([name, label]) => {
      const value = values[name];
      return typeof value === 'string' && value ? [{ name, label, value }] : [];
    });
  });

  protected readonly explanation = computed(() => {
    const state = this.state();
    return state.status === 'done' ? state.explanation : undefined;
  });

  protected explain(regenerate = false): void {
    this.running?.unsubscribe();
    this.state.set({ status: 'streaming', fields: {} });
    const { text, kind } = this.selection();
    this.running = this.api
      .stream({ sentenceId: this.data.sentenceId, selectedText: text, kind, regenerate })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (event) => {
          switch (event.type) {
            case 'field':
              this.state.update((s) => (s.status === 'streaming' ? { ...s, fields: { ...s.fields, [event.name]: event.value } } : s));
              break;
            case 'reset':
              this.state.set({ status: 'streaming', fields: {} });
              break;
            case 'done':
              this.state.set({ status: 'done', explanation: event.explanation });
              break;
            case 'error':
              this.fail(event.message);
              break;
          }
        },
        error: (failure: unknown) => this.fail(toAppError(failure).message),
        complete: () => {
          if (this.state().status === 'streaming') this.fail('The explanation stopped. Try again.');
        },
      });
  }

  private fail(message: string): void {
    this.state.set(this.data.demo ? { status: 'error', message: DEMO_NOT_STORED_MESSAGE, retry: false } : { status: 'error', message, retry: true });
  }

  /** MVP_SPEC S9: the *Sentence* button selects the whole sentence (and explains it when explanations are on). */
  protected selectSentence(): void {
    this.selection.set({ text: this.data.sentenceText, kind: 'sentence' });
    if (this.data.explanations) this.explain();
    else this.state.set({ status: 'idle' });
  }

  protected save(): void {
    const explanation = this.explanation();
    this.ref.dismiss(
      explanation
        ? { action: 'save', headword: explanation.headword ?? undefined, note: explanation.meaningInContext }
        : { action: 'save' },
    );
  }

  protected async listen(): Promise<void> {
    this.listening.set(true);
    this.listenError.set(undefined);
    try {
      await this.player.play(this.data.targetLanguage, this.selection().text);
    } catch (failure: unknown) {
      this.listenError.set(this.data.demo ? DEMO_NOT_STORED_MESSAGE : toAppError(failure).message);
    } finally {
      this.listening.set(false);
    }
  }

  protected setRate(rate: SpeechRate): void {
    this.player.setRate(rate);
  }

  protected openSaved(itemId: string): void {
    this.ref.dismiss({ action: 'open', itemId });
  }

  protected close(): void {
    this.player.stop();
    this.ref.dismiss();
  }
}
