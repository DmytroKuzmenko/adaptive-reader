import { Component, inject, input, signal } from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule, Validators } from '@angular/forms';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { Router } from '@angular/router';
import { AccountApi } from '../../core/api/account-api';
import { DemoMode } from '../../core/demo/demo-mode';
import { toAppError } from '../../core/errors/problem-details';

@Component({
  selector: 'app-login-page',
  imports: [MatButtonModule, MatFormFieldModule, MatInputModule, MatProgressBarModule, ReactiveFormsModule],
  templateUrl: './login-page.html',
  styleUrl: './login-page.scss',
})
export class LoginPage {
  private readonly api = inject(AccountApi);
  private readonly router = inject(Router);
  protected readonly demo = inject(DemoMode);

  /** Where to go after signing in (query parameter set by the guard or the 401 interceptor). */
  readonly returnUrl = input<string>();

  protected readonly password = new FormControl('', { nonNullable: true, validators: [Validators.required] });
  // A form group directive is what turns the native submit into (ngSubmit) without a page reload.
  protected readonly form = new FormGroup({ password: this.password });
  protected readonly busy = signal(false);
  protected readonly error = signal<string | undefined>(undefined);

  /** MVP_SPEC S17: a visitor of the public demo enters without a password. */
  protected enterDemo(): void {
    this.busy.set(true);
    this.error.set(undefined);
    this.demo.enter().subscribe({
      next: () => void this.router.navigateByUrl(safeReturnUrl(this.returnUrl())),
      error: (failure: unknown) => {
        this.busy.set(false);
        this.error.set(toAppError(failure).message);
      },
    });
  }

  protected submit(): void {
    this.password.markAsTouched();
    if (this.password.invalid || this.busy()) return;

    this.busy.set(true);
    this.error.set(undefined);
    this.api.login(this.password.value).subscribe({
      next: () => void this.router.navigateByUrl(safeReturnUrl(this.returnUrl())),
      error: (failure: unknown) => {
        this.busy.set(false);
        this.password.reset();
        this.error.set(toAppError(failure).message);
      },
    });
  }
}

/** Only same-app paths are followed, so a crafted link cannot send the user to another site after login. */
export function safeReturnUrl(value: string | undefined): string {
  return value && value.startsWith('/') && !value.startsWith('//') && !value.startsWith('/login') ? value : '/library';
}
