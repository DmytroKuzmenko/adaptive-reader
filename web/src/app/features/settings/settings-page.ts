import { Component, computed, effect, inject, signal } from '@angular/core';
import { takeUntilDestroyed, toSignal } from '@angular/core/rxjs-interop';
import { AbstractControl, FormControl, FormGroup, ReactiveFormsModule, ValidationErrors } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { Router, RouterLink } from '@angular/router';
import { AuthService } from '../../core/auth/auth.service';
import { toAppError } from '../../core/errors/problem-details';
import { LANGUAGE_CHOICES, OTHER, choiceFor, normalizeLanguageTag } from './language';

@Component({
  selector: 'app-settings-page',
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
  templateUrl: './settings-page.html',
  styleUrl: './settings-page.scss',
})
export class SettingsPage {
  private readonly auth = inject(AuthService);
  private readonly router = inject(Router);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly choices = LANGUAGE_CHOICES;
  protected readonly other = OTHER;

  protected readonly form = new FormGroup({
    choice: new FormControl('en', { nonNullable: true }),
    custom: new FormControl('', { nonNullable: true, validators: [(c) => this.customValidator(c)] }),
  });

  protected readonly saving = signal(false);
  protected readonly signingOut = signal(false);
  protected readonly error = signal<string | undefined>(undefined);
  private readonly choice = toSignal(this.form.controls.choice.valueChanges, { initialValue: 'en' });
  protected readonly isOther = computed(() => this.choice() === OTHER);

  constructor() {
    // The custom code is only validated while "Other…" is chosen.
    this.form.controls.choice.valueChanges.pipe(takeUntilDestroyed()).subscribe(() => this.form.controls.custom.updateValueAndValidity());

    // Show the stored value once the user is known (it always is behind the guard).
    effect(() => {
      const current = this.auth.user()?.explanationLanguage;
      if (current === undefined) return;
      this.form.patchValue({ choice: choiceFor(current), custom: choiceFor(current) === OTHER ? current : '' }, { emitEvent: true });
      this.form.markAsPristine();
    });
  }

  protected save(): void {
    this.form.markAllAsTouched();
    if (this.form.invalid || this.saving()) return;

    const { choice, custom } = this.form.getRawValue();
    const language = choice === OTHER ? normalizeLanguageTag(custom) : choice;
    if (!language) return;

    this.saving.set(true);
    this.error.set(undefined);
    this.auth.updateExplanationLanguage(language).subscribe({
      next: () => {
        this.saving.set(false);
        this.snackBar.open('Explanation language saved.', undefined, { duration: 3000 });
      },
      error: (failure: unknown) => {
        this.saving.set(false);
        this.error.set(toAppError(failure).message);
      },
    });
  }

  protected signOut(): void {
    if (this.signingOut()) return;
    this.signingOut.set(true);
    const done = () => void this.router.navigate(['/login']);
    this.auth.logout().subscribe({ next: done, error: done });
  }

  private customValidator(control: AbstractControl<string>): ValidationErrors | null {
    if (this.form === undefined || this.form.controls.choice.value !== OTHER) return null;
    return normalizeLanguageTag(control.value) ? null : { languageTag: true };
  }
}
