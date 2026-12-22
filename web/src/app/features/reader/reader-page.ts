import { Component, DestroyRef, afterRenderEffect, computed, effect, inject, input, signal, untracked } from '@angular/core';
import { rxResource, toSignal } from '@angular/core/rxjs-interop';
import { MatBottomSheet } from '@angular/material/bottom-sheet';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatToolbarModule } from '@angular/material/toolbar';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { filter, of, switchMap } from 'rxjs';
import { EncounterMark } from '../../core/api/api-types';
import { VocabularyApi } from '../../core/api/vocabulary-api';
import { DocumentsApi } from '../../core/api/documents-api';
import { toAppError } from '../../core/errors/problem-details';
import { ProgressTracker } from './progress-tracker';
import { ThrottledSender } from './throttled-sender';
import { FONT_SIZE_STEPS, FontSizeSetting, FontSizeStep } from './font-size';
import { groupParagraphs } from './paragraphs';
import { SaveDialog, SaveDialogData, SaveDialogResult } from './save-dialog';
import { ReaderSelection, phraseFromSelection, wordFromTarget } from './selection';
import { SelectionSheet, SelectionSheetData, SelectionSheetResult } from './selection-sheet';
import { Session } from '../../core/auth/session';
import { DemoMode } from '../../core/demo/demo-mode';
import { Segment, segmentSentence } from './tokens';

export const PROGRESS_INTERVAL_MS = 2000;

/** How long a native selection must stay unchanged before it opens the action sheet (handles are still moving). */
export const SELECTION_SETTLE_MS = 400;

const HAS_LETTER = /\p{L}/u;

interface Position {
  sectionId: string;
  sentenceId: string;
}

@Component({
  selector: 'app-reader-page',
  imports: [
    MatButtonModule,
    MatButtonToggleModule,
    MatIconModule,
    MatListModule,
    MatProgressBarModule,
    MatSidenavModule,
    MatToolbarModule,
    RouterLink,
  ],
  templateUrl: './reader-page.html',
  host: { '(document:keydown)': 'onKey($event)' },
  styleUrl: './reader-page.scss',
})
export class ReaderPage {
  private readonly api = inject(DocumentsApi);
  private readonly router = inject(Router);
  private readonly vocabulary = inject(VocabularyApi);
  private readonly bottomSheet = inject(MatBottomSheet);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly session = inject(Session);
  private readonly demo = inject(DemoMode);
  protected readonly fontSize = inject(FontSizeSetting);

  /** `#<sentenceId>` from a link such as the vocabulary page's *Open in reader* (MVP_SPEC S11). */
  private readonly fragment = toSignal(inject(ActivatedRoute).fragment);

  /** Route parameters (bound through `withComponentInputBinding`). */
  readonly documentId = input.required<string>();
  readonly sectionId = input<string>();

  protected readonly steps = FONT_SIZE_STEPS;

  protected readonly document = rxResource({
    params: () => this.documentId(),
    stream: ({ params }) => this.api.get(params),
  });

  protected readonly section = rxResource({
    params: () => {
      const sectionId = this.sectionId();
      return sectionId ? { documentId: this.documentId(), sectionId } : undefined;
    },
    stream: ({ params }) => (params ? this.api.getSection(params.documentId, params.sectionId) : of(undefined)),
  });

  // `resource.value()` throws while the resource is in an error state, so read it through these.
  protected readonly doc = computed(() => (this.document.hasValue() ? this.document.value() : undefined));
  protected readonly current = computed(() => (this.section.hasValue() ? this.section.value() : undefined));

  protected readonly paragraphs = computed(() => groupParagraphs(this.current()?.sentences ?? []));

  /** Saves made while this section is open; the section payload has the older ones (MVP_SPEC S11 marking). */
  private readonly addedMarks = signal<EncounterMark[]>([]);

  private readonly surfaceForms = computed(() => {
    const forms = new Map<string, string[]>();
    for (const mark of [...(this.current()?.encounters ?? []), ...this.addedMarks()]) {
      forms.set(mark.sentenceId, [...(forms.get(mark.sentenceId) ?? []), mark.surfaceForm]);
    }
    return forms;
  });

  /** Each sentence split into word tokens and the text between them, with saved surface forms marked. */
  protected readonly segments = computed(() => {
    const forms = this.surfaceForms();
    const result = new Map<string, Segment[]>();
    for (const sentence of this.current()?.sentences ?? []) {
      result.set(sentence.id, segmentSentence(sentence.text, forms.get(sentence.id)));
    }
    return result;
  });

  /** The selection whose action sheet or save dialog is open; its sentence is highlighted. */
  protected readonly selected = signal<ReaderSelection | undefined>(undefined);

  protected readonly error = computed(() => {
    const failure = this.document.error() ?? this.section.error();
    return failure ? toAppError(failure.cause ?? failure) : undefined;
  });

  protected readonly loading = computed(() => this.document.isLoading() || this.section.isLoading());

  /** The newest position known to be saved (or just sent) for the open document; restored when its section opens. */
  private saved: (Position & { documentId: string }) | undefined;

  /** The section once both it and its document header are available (the saved position needs the header). */
  private readonly ready = computed(() => {
    const section = this.current();
    const document = this.doc();
    return section && document && document.id === section.documentId ? section : undefined;
  });

  constructor() {
    // Marks added locally belong to the section they were made in.
    effect(() => {
      this.current();
      this.addedMarks.set([]);
    });

    // Phrase selection (MVP_SPEC S9): a native selection that has settled opens the action sheet.
    let settle: ReturnType<typeof setTimeout> | undefined;
    const onSelectionChange = () => {
      clearTimeout(settle);
      settle = setTimeout(() => {
        const root = window.document.querySelector<HTMLElement>('article.text');
        const phrase = root && !this.selected() ? phraseFromSelection(root, window.getSelection()) : null;
        if (phrase) this.openActions(phrase);
      }, SELECTION_SETTLE_MS);
    };
    window.document.addEventListener('selectionchange', onSelectionChange);
    inject(DestroyRef).onDestroy(() => {
      clearTimeout(settle);
      window.document.removeEventListener('selectionchange', onSelectionChange);
    });

    // `/read/:documentId` has no section: open the saved one, or the first.
    effect(() => {
      const doc = this.doc();
      if (doc && !this.sectionId() && doc.sections.length > 0) {
        const saved = doc.progress && doc.sections.some((s) => s.id === doc.progress?.sectionId) ? doc.progress.sectionId : undefined;
        void this.router.navigate(['/read', doc.id, saved ?? doc.sections[0].id], { replaceUrl: true });
      }
    });

    // Once a section is rendered: restore the position, report it at once (MVP_SPEC S8), then track scrolling.
    afterRenderEffect((onCleanup) => {
      const section = this.ready();
      if (!section || section.sentences.length === 0) return;

      const root = window.document.querySelector<HTMLElement>('article.text');
      if (!root) return;

      const documentId = section.documentId;
      const sender = new ThrottledSender<Position>(
        (position) => {
          this.saved = { documentId, ...position };
          // The public demo keeps no progress on the server (MVP_SPEC S17).
          if (!this.demo.enabled()) this.api.saveProgress(documentId, position).subscribe({ error: () => undefined });
        },
        PROGRESS_INTERVAL_MS,
        (a, b) => a.sentenceId === b.sentenceId,
      );

      const progress = untracked(() => this.doc()?.progress);
      const saved = this.saved?.documentId === documentId ? this.saved : progress ?? undefined;
      const savedElement =
        saved?.sectionId === section.id
          ? root.querySelector<HTMLElement>(`[data-sentence-id="${CSS.escape(saved.sentenceId)}"]`)
          : null;

      // A link to a sentence wins over the saved position: the user asked to see that sentence.
      const jump = untracked(() => this.fragment());
      const jumpElement = jump ? root.querySelector<HTMLElement>(`[data-sentence-id="${CSS.escape(jump)}"]`) : null;

      let target = section.sentences[0].id;
      if (jumpElement && jump) {
        target = jump;
        jumpElement.scrollIntoView?.({ block: 'center' });
        jumpElement.classList.add('jump');
      } else if (savedElement && saved) {
        target = saved.sentenceId;
        savedElement.scrollIntoView?.({ block: 'start' });
      } else {
        window.scrollTo({ top: 0 });
      }
      sender.immediate({ sectionId: section.id, sentenceId: target });

      const tracker = new ProgressTracker(root, (sentenceId) => sender.push({ sectionId: section.id, sentenceId }));

      const onHidden = () => {
        if (window.document.visibilityState === 'hidden') sender.flush();
      };
      const onPageHide = () => sender.flush();
      window.document.addEventListener('visibilitychange', onHidden);
      window.addEventListener('pagehide', onPageHide);

      onCleanup(() => {
        window.document.removeEventListener('visibilitychange', onHidden);
        window.removeEventListener('pagehide', onPageHide);
        tracker.dispose();
        sender.flush();
      });
    });
  }

  /** Word selection: a tap on a token, unless the user is making a native selection. */
  protected onTextClick(event: MouseEvent): void {
    const native = window.getSelection();
    if ((native && !native.isCollapsed) || this.selected()) return;
    const word = wordFromTarget(event.target);
    if (word) this.openActions(word);
  }

  /** The vocabulary item saved with exactly this surface form from this sentence (MVP_SPEC S9). */
  protected savedItemId(selection: ReaderSelection): string | undefined {
    return [...(this.current()?.encounters ?? []), ...this.addedMarks()].find(
      (m) => m.sentenceId === selection.sentenceId && m.surfaceForm === selection.text,
    )?.vocabularyItemId;
  }

  private openActions(selection: ReaderSelection): void {
    this.selected.set(selection);
    // The sheet replaces the native selection menu on phones.
    window.getSelection()?.removeAllRanges();
    const sentenceText = this.sentenceText(selection.sentenceId);
    this.bottomSheet
      .open<SelectionSheet, SelectionSheetData, SelectionSheetResult>(SelectionSheet, {
        data: {
          sentenceId: selection.sentenceId,
          sentenceText,
          text: selection.text,
          kind: selection.kind,
          savedItemId: this.savedItemId(selection),
          canSave: HAS_LETTER.test(selection.text) && !this.demo.enabled(),
          explanations: this.session.me()?.features.explanations ?? false,
          speech: this.session.me()?.features.speech ?? false,
          targetLanguage: this.doc()?.language ?? 'en',
          demo: this.demo.enabled(),
        },
      })
      .afterDismissed()
      .subscribe((result) => {
        if (result?.action === 'save') this.save(selection, result);
        else {
          this.selected.set(undefined);
          if (result?.action === 'open') void this.router.navigate(['/vocabulary', result.itemId]);
        }
      });
  }

  private sentenceText(sentenceId: string): string {
    return this.current()?.sentences.find((s) => s.id === sentenceId)?.text ?? '';
  }

  private save(selection: ReaderSelection, prefill: { headword?: string; note?: string }): void {
    const language = this.doc()?.language ?? '';
    const sentenceText = this.sentenceText(selection.sentenceId);
    this.dialog
      .open<SaveDialog, SaveDialogData, SaveDialogResult>(SaveDialog, {
        data: { surfaceForm: selection.text, sentenceText, headword: prefill.headword, note: prefill.note },
        width: '32rem',
      })
      .afterClosed()
      .pipe(
        filter((result): result is SaveDialogResult => !!result),
        switchMap((result) =>
          this.vocabulary.save({ language, sentenceId: selection.sentenceId, surfaceForm: selection.text, ...result }),
        ),
      )
      .subscribe({
        next: (saved) => {
          this.addedMarks.update((marks) => [
            ...marks,
            { sentenceId: selection.sentenceId, surfaceForm: selection.text, vocabularyItemId: saved.item.id },
          ]);
          this.snackBar.open(`Saved “${saved.item.headword}” to Learning`, undefined, { duration: 3000 });
          this.selected.set(undefined);
        },
        error: (failure: unknown) => {
          this.snackBar.open(toAppError(failure).message, 'Dismiss', { duration: 6000 });
          this.selected.set(undefined);
        },
        complete: () => this.selected.set(undefined),
      });
  }

  /** Desktop: left and right arrows move between sections, unless the user is typing or a sheet or dialog is open. */
  protected onKey(event: KeyboardEvent): void {
    if (event.key !== 'ArrowLeft' && event.key !== 'ArrowRight') return;
    if (event.altKey || event.ctrlKey || event.metaKey || event.shiftKey || this.selected()) return;
    const target = event.target as HTMLElement | null;
    if (target?.closest?.('input, textarea, select, [contenteditable="true"], .cdk-overlay-container')) return;
    const current = this.current();
    const next = event.key === 'ArrowLeft' ? current?.previousSectionId : current?.nextSectionId;
    if (current && next) {
      event.preventDefault();
      void this.router.navigate(['/read', current.documentId, next]);
    }
  }

  protected setFontSize(step: FontSizeStep): void {
    this.fontSize.set(step);
  }

  protected reload(): void {
    this.document.reload();
    this.section.reload();
  }
}
