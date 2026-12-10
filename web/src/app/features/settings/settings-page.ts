import { Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { RouterLink } from '@angular/router';
import { AccountApi } from '../../core/api/account-api';
import { Session } from '../../core/auth/session';
import { toAppError } from '../../core/errors/problem-details';
import { AiUsagePanel } from './ai-usage';

/** Languages offered for explanations. The API accepts any language tag; these are the ones that make sense here. */
export const EXPLANATION_LANGUAGES: readonly { code: string; label: string }[] = [
  { code: 'en', label: 'English' },
  { code: 'de', label: 'Deutsch' },
  { code: 'ru', label: 'Русский' },
  { code: 'uk', label: 'Українська' },
];

@Component({
  selector: 'app-settings-page',
  imports: [
    AiUsagePanel,
    MatButtonModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressBarModule,
    MatToolbarModule,
    RouterLink,
  ],
  templateUrl: './settings-page.html',
  styleUrl: './settings-page.scss',
})
export class SettingsPage {
  private readonly api = inject(AccountApi);
  private readonly session = inject(Session);
  private readonly snackBar = inject(MatSnackBar);

  protected readonly languages = EXPLANATION_LANGUAGES;
  protected readonly me = rxResource({ stream: () => this.api.me() });
  protected readonly saving = signal(false);

  protected errorMessage(): string {
    const failure = this.me.error();
    return toAppError(failure?.cause ?? failure).message;
  }

  /** Includes a language set elsewhere (API) so the select never shows a blank value. */
  protected options(current: string): readonly { code: string; label: string }[] {
    return this.languages.some((l) => l.code === current) ? this.languages : [...this.languages, { code: current, label: current }];
  }

  protected setLanguage(code: string): void {
    this.saving.set(true);
    this.api.updateSettings(code).subscribe({
      next: (me) => {
        this.saving.set(false);
        this.session.set(me);
        this.me.set(me);
        this.snackBar.open('Saved', undefined, { duration: 2000 });
      },
      error: (failure: unknown) => {
        this.saving.set(false);
        this.me.reload();
        this.snackBar.open(toAppError(failure).message, 'Dismiss', { duration: 6000 });
      },
    });
  }
}
