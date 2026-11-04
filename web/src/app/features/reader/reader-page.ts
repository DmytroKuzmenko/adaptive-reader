import { Component, afterRenderEffect, computed, effect, inject, input, untracked } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatIconModule } from '@angular/material/icon';
import { MatListModule } from '@angular/material/list';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSidenavModule } from '@angular/material/sidenav';
import { MatToolbarModule } from '@angular/material/toolbar';
import { Router, RouterLink } from '@angular/router';
import { of } from 'rxjs';
import { DocumentsApi } from '../../core/api/documents-api';
import { toAppError } from '../../core/errors/problem-details';
import { ProgressTracker } from './progress-tracker';
import { ThrottledSender } from './throttled-sender';
import { FONT_SIZE_STEPS, FontSizeSetting, FontSizeStep } from './font-size';
import { groupParagraphs } from './paragraphs';

export const PROGRESS_INTERVAL_MS = 2000;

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
  styleUrl: './reader-page.scss',
})
export class ReaderPage {
  private readonly api = inject(DocumentsApi);
  private readonly router = inject(Router);
  protected readonly fontSize = inject(FontSizeSetting);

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
          this.api.saveProgress(documentId, position).subscribe({ error: () => undefined });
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

      let target = section.sentences[0].id;
      if (savedElement && saved) {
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

  protected setFontSize(step: FontSizeStep): void {
    this.fontSize.set(step);
  }

  protected reload(): void {
    this.document.reload();
    this.section.reload();
  }
}
