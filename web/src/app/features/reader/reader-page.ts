import { Component, computed, effect, inject, input } from '@angular/core';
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
import { FONT_SIZE_STEPS, FontSizeSetting, FontSizeStep } from './font-size';
import { groupParagraphs } from './paragraphs';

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

  constructor() {
    // `/read/:documentId` has no section: continue at the first one (the saved position arrives with Slice 4).
    effect(() => {
      const doc = this.doc();
      if (doc && !this.sectionId() && doc.sections.length > 0) {
        void this.router.navigate(['/read', doc.id, doc.sections[0].id], { replaceUrl: true });
      }
    });

    // A new section starts at its first sentence.
    effect(() => {
      if (this.current()) {
        window.scrollTo({ top: 0 });
      }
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
