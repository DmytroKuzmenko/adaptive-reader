import { Component, inject } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MAT_DIALOG_DATA, MatDialogModule, MatDialogRef } from '@angular/material/dialog';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';

export interface SaveDialogData {
  surfaceForm: string;
  sentenceText: string;
  /** Prefill from the explanation's suggestion; the user confirms or edits it (DECISIONS D5). */
  headword?: string;
  note?: string;
}

export interface SaveDialogResult {
  headword: string;
  note: string;
}

const HAS_LETTER = /\p{L}/u;

/** Confirms the headword (editable, e.g. `gehen` for `ging`) and an optional note before saving (MVP_SPEC S10). */
@Component({
  selector: 'app-save-dialog',
  imports: [MatButtonModule, MatDialogModule, MatFormFieldModule, MatInputModule, ReactiveFormsModule],
  template: `
    <h2 mat-dialog-title>Save to Learning</h2>
    <form [formGroup]="form" (ngSubmit)="submit()" novalidate>
      <mat-dialog-content class="content">
        <p class="sentence">{{ data.sentenceText }}</p>
        <mat-form-field>
          <mat-label>Headword</mat-label>
          <input matInput formControlName="headword" autocomplete="off" />
          <mat-hint>The form to learn, for example the infinitive.</mat-hint>
          @if (form.controls.headword.invalid) {
            <mat-error>Enter 1–100 characters with at least one letter.</mat-error>
          }
        </mat-form-field>
        <mat-form-field>
          <mat-label>Note (optional)</mat-label>
          <textarea matInput formControlName="note" rows="3"></textarea>
          @if (form.controls.note.hasError('maxlength')) {
            <mat-error>The note can have at most 1000 characters.</mat-error>
          }
        </mat-form-field>
      </mat-dialog-content>
      <mat-dialog-actions align="end">
        <button mat-button type="button" mat-dialog-close>Cancel</button>
        <button mat-flat-button type="submit">Save</button>
      </mat-dialog-actions>
    </form>
  `,
  styles: `
    .content {
      display: flex;
      flex-direction: column;
      gap: 4px;
    }
    .sentence {
      margin: 0 0 16px;
      color: var(--mat-sys-on-surface-variant);
    }
  `,
})
export class SaveDialog {
  protected readonly data = inject<SaveDialogData>(MAT_DIALOG_DATA);
  private readonly ref = inject<MatDialogRef<SaveDialog, SaveDialogResult>>(MatDialogRef);

  protected readonly form = new FormGroup({
    headword: new FormControl(this.data.headword ?? this.data.surfaceForm, {
      nonNullable: true,
      validators: [
        Validators.required,
        Validators.maxLength(100),
        (c) => (HAS_LETTER.test(c.value as string) ? null : { letter: true }),
      ],
    }),
    note: new FormControl(this.data.note ?? '', { nonNullable: true, validators: [Validators.maxLength(1000)] }),
  });

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid) return;
    const { headword, note } = this.form.getRawValue();
    this.ref.close({ headword: headword.trim(), note });
  }
}
