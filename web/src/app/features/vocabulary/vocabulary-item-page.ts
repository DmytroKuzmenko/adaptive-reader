import { DatePipe } from '@angular/common';
import { Component, computed, inject, input, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatDialog } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { Router, RouterLink } from '@angular/router';
import { filter, switchMap } from 'rxjs';
import { Encounter, VocabularyItem, VocabularyStatus } from '../../core/api/api-types';
import { VocabularyApi } from '../../core/api/vocabulary-api';
import { AppError, toAppError } from '../../core/errors/problem-details';
import { ConfirmDialog, ConfirmDialogData } from './confirm-dialog';
import { splitAround } from './highlight';

const HAS_LETTER = /\p{L}/u;

/** MVP_SPEC S11: one vocabulary item, every place it was met, and its edits. */
@Component({
  selector: 'app-vocabulary-item-page',
  imports: [
    DatePipe,
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressBarModule,
    MatToolbarModule,
    ReactiveFormsModule,
    RouterLink,
  ],
  templateUrl: './vocabulary-item-page.html',
  styleUrl: './vocabulary-item-page.scss',
})
export class VocabularyItemPage {
  private readonly api = inject(VocabularyApi);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly router = inject(Router);

  /** Route parameter. */
  readonly id = input.required<string>();

  protected readonly item = rxResource({ params: () => this.id(), stream: ({ params }) => this.api.get(params) });
  protected readonly current = computed(() => (this.item.hasValue() ? this.item.value() : undefined));
  protected readonly loadError = computed(() => {
    const failure = this.item.error();
    return failure ? toAppError(failure.cause ?? failure) : undefined;
  });

  protected readonly busy = signal(false);
  protected readonly editingHeadword = signal(false);
  protected readonly headwordError = signal<AppError | undefined>(undefined);
  protected readonly headwordForm = new FormGroup({
    headword: new FormControl('', {
      nonNullable: true,
      validators: [Validators.required, Validators.maxLength(100), (c) => (HAS_LETTER.test(c.value as string) ? null : { letter: true })],
    }),
  });

  /** The encounter whose note is being edited, and its draft. */
  protected readonly editingNote = signal<string | undefined>(undefined);
  protected readonly noteForm = new FormGroup({ note: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(1000)] }) });

  protected readonly split = splitAround;

  protected startHeadwordEdit(item: VocabularyItem): void {
    this.headwordForm.setValue({ headword: item.headword });
    this.headwordError.set(undefined);
    this.editingHeadword.set(true);
  }

  protected saveHeadword(item: VocabularyItem): void {
    this.headwordForm.markAllAsTouched();
    if (this.headwordForm.invalid) return;
    this.change(item, { headword: this.headwordForm.getRawValue().headword.trim() }, () => this.editingHeadword.set(false));
  }

  protected setStatus(item: VocabularyItem, status: VocabularyStatus): void {
    if (status !== item.status) this.change(item, { status });
  }

  protected startNoteEdit(encounter: Encounter): void {
    this.noteForm.setValue({ note: encounter.note ?? '' });
    this.editingNote.set(encounter.id);
  }

  protected saveNote(item: VocabularyItem, encounter: Encounter): void {
    if (this.noteForm.invalid) return;
    this.busy.set(true);
    this.api.updateEncounter(item.id, encounter.id, this.noteForm.getRawValue().note).subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.editingNote.set(undefined);
        this.item.set({ ...item, encounters: item.encounters.map((e) => (e.id === updated.id ? updated : e)) });
      },
      error: (failure: unknown) => this.fail(failure),
    });
  }

  protected deleteEncounter(item: VocabularyItem, encounter: Encounter): void {
    this.confirm({ title: 'Delete this encounter?', message: `“${encounter.sentenceText}” will be removed from “${item.headword}”. The item stays.`, action: 'Delete' })
      .pipe(switchMap(() => this.api.removeEncounter(item.id, encounter.id)))
      .subscribe({
        next: () => this.item.set({ ...item, encounters: item.encounters.filter((e) => e.id !== encounter.id) }),
        error: (failure: unknown) => this.fail(failure),
      });
  }

  protected deleteItem(item: VocabularyItem): void {
    this.confirm({ title: `Delete “${item.headword}”?`, message: 'The item and all its encounters will be removed. This cannot be undone.', action: 'Delete' })
      .pipe(switchMap(() => this.api.remove(item.id)))
      .subscribe({
        next: () => void this.router.navigate(['/vocabulary']),
        error: (failure: unknown) => this.fail(failure),
      });
  }

  /** The reader position of an encounter, when its document still exists. */
  protected readerLink(encounter: Encounter): string[] | null {
    return encounter.documentId && encounter.sectionId && encounter.sentenceId ? ['/read', encounter.documentId, encounter.sectionId] : null;
  }

  private change(item: VocabularyItem, change: { status?: VocabularyStatus; headword?: string }, done?: () => void): void {
    this.busy.set(true);
    this.headwordError.set(undefined);
    this.api.update(item.id, change).subscribe({
      next: (updated) => {
        this.busy.set(false);
        this.item.set(updated);
        done?.();
      },
      error: (failure: unknown) => {
        this.busy.set(false);
        const error = toAppError(failure);
        if (change.headword !== undefined && (error.code === 'headword_taken' || error.code === 'invalid_headword')) {
          this.headwordError.set(error);
        } else {
          this.snackBar.open(error.message, 'Dismiss', { duration: 6000 });
        }
      },
    });
  }

  private confirm(data: ConfirmDialogData) {
    return this.dialog
      .open<ConfirmDialog, ConfirmDialogData, boolean>(ConfirmDialog, { data })
      .afterClosed()
      .pipe(filter((confirmed) => confirmed === true));
  }

  private fail(failure: unknown): void {
    this.busy.set(false);
    const error = toAppError(failure);
    this.snackBar.open(error.message, 'Dismiss', { duration: 6000 });
    if (error.status === 404) this.item.reload();
  }
}
