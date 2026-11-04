import { Component, inject, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { Router, RouterLink } from '@angular/router';
import { AppError, toAppError } from '../../core/errors/problem-details';
import { DocumentsApi } from '../../core/api/documents-api';
import { MAX_TEXT_LENGTH, MAX_TITLE_LENGTH, notBlank } from './validators';

@Component({
  selector: 'app-import-page',
  imports: [
    MatButtonModule,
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

  protected readonly saving = signal(false);
  protected readonly error = signal<AppError | undefined>(undefined);

  protected submit(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;

    this.saving.set(true);
    this.error.set(undefined);
    this.api.create(this.form.getRawValue()).subscribe({
      next: (created) => void this.router.navigate(['/read', created.id]),
      error: (failure: unknown) => {
        this.saving.set(false);
        this.error.set(toAppError(failure));
      },
    });
  }

  protected setLanguage(value: string): void {
    if (value === 'de' || value === 'en') this.form.controls.language.setValue(value);
  }
}
