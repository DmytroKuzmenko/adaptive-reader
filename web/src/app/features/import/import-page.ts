import { NgTemplateOutlet } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { Router, RouterLink } from '@angular/router';
import { AppError, toAppError } from '../../core/errors/problem-details';
import { DocumentsApi } from '../../core/api/documents-api';
import { MAX_EPUB_BYTES, MAX_TEXT_LENGTH, MAX_TITLE_LENGTH, notBlank } from './validators';

@Component({
  selector: 'app-import-page',
  imports: [
    NgTemplateOutlet,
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
  templateUrl: './import-page.html',
  styleUrl: './import-page.scss',
})
export class ImportPage {
  private readonly api = inject(DocumentsApi);
  private readonly router = inject(Router);

  protected readonly maxTitle = MAX_TITLE_LENGTH;
  protected readonly maxText = MAX_TEXT_LENGTH;

  protected readonly form = new FormGroup({
    language: new FormControl<'de' | 'en'>('en', { nonNullable: true }),
    title: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(MAX_TITLE_LENGTH)] }),
    text: new FormControl('', { nonNullable: true, validators: [notBlank, Validators.maxLength(MAX_TEXT_LENGTH)] }),
  });

  /** Paste text or upload an EPUB book (MVP_SPEC S1, S1a). */
  protected readonly mode = signal<'paste' | 'epub'>('paste');

  protected readonly epubForm = new FormGroup({
    // Empty means "use the language the book declares".
    language: new FormControl<'' | 'de' | 'en'>('', { nonNullable: true }),
    title: new FormControl('', { nonNullable: true, validators: [Validators.maxLength(MAX_TITLE_LENGTH)] }),
  });

  protected readonly file = signal<File | undefined>(undefined);
  protected readonly fileError = signal<string | undefined>(undefined);

  protected readonly saving = signal(false);
  protected readonly error = signal<AppError | undefined>(undefined);

  /** Set once the import succeeded, so navigating to the new document does not ask. */
  private imported = false;

  /** Pasted text or a chosen file that was not imported yet would be lost by leaving. */
  hasUnsavedInput(): boolean {
    return !this.imported && (this.form.controls.text.value.trim().length > 0 || this.file() !== undefined);
  }

  protected setMode(mode: 'paste' | 'epub'): void {
    this.mode.set(mode);
    this.error.set(undefined);
  }

  protected chooseFile(input: HTMLInputElement): void {
    const file = input.files?.[0];
    this.error.set(undefined);
    this.file.set(file);
    this.fileError.set(file && file.size > MAX_EPUB_BYTES ? 'The file is larger than 20 MB.' : undefined);
  }

  protected submit(): void {
    if (this.mode() === 'epub') {
      this.submitEpub();
      return;
    }

    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;

    this.saving.set(true);
    this.error.set(undefined);
    this.api.create(this.form.getRawValue()).subscribe({
      next: (created) => {
        this.imported = true;
        void this.router.navigate(['/read', created.id]);
      },
      error: (failure: unknown) => {
        this.saving.set(false);
        this.error.set(toAppError(failure));
      },
    });
  }

  private submitEpub(): void {
    const file = this.file();
    if (!file) {
      this.fileError.set('Choose an EPUB file.');
      return;
    }
    if (this.fileError() || this.epubForm.invalid || this.saving()) return;

    this.saving.set(true);
    this.error.set(undefined);
    this.api.importEpub({ file, ...this.epubForm.getRawValue() }).subscribe({
      next: (created) => {
        this.imported = true;
        void this.router.navigate(['/read', created.id]);
      },
      error: (failure: unknown) => {
        this.saving.set(false);
        const error = toAppError(failure);
        // The book declares neither German nor English: say what to do instead of the generic message.
        if (error.code === 'invalid_language' && !this.epubForm.controls.language.value) {
          error.message = 'The book does not say whether it is German or English. Choose the language and try again.';
        }
        this.error.set(error);
      },
    });
  }

  protected setEpubLanguage(value: string): void {
    if (value === '' || value === 'de' || value === 'en') this.epubForm.controls.language.setValue(value);
  }

  protected setLanguage(value: string): void {
    if (value === 'de' || value === 'en') this.form.controls.language.setValue(value);
  }
}
