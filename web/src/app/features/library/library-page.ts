import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatDialog } from '@angular/material/dialog';
import { MatIconModule } from '@angular/material/icon';
import { MatMenuModule } from '@angular/material/menu';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatSnackBar } from '@angular/material/snack-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { Router, RouterLink } from '@angular/router';
import { filter, switchMap } from 'rxjs';
import { DocumentSummary } from '../../core/api/api-types';
import { AccountApi } from '../../core/api/account-api';
import { DocumentsApi } from '../../core/api/documents-api';
import { Session } from '../../core/auth/session';
import { DemoMode } from '../../core/demo/demo-mode';
import { toAppError } from '../../core/errors/problem-details';
import { ConfirmDeleteDialog } from './dialogs/confirm-delete-dialog';
import { RenameDialog } from './dialogs/rename-dialog';

@Component({
  selector: 'app-library-page',
  imports: [
    DecimalPipe,
    MatButtonModule,
    MatIconModule,
    MatMenuModule,
    MatProgressBarModule,
    MatToolbarModule,
    RouterLink,
  ],
  templateUrl: './library-page.html',
  styleUrl: './library-page.scss',
})
export class LibraryPage {
  private readonly api = inject(DocumentsApi);
  private readonly dialog = inject(MatDialog);
  private readonly snackBar = inject(MatSnackBar);
  private readonly account = inject(AccountApi);
  private readonly session = inject(Session);
  private readonly router = inject(Router);
  protected readonly demo = inject(DemoMode);

  protected readonly documents = rxResource({ stream: () => this.api.list() });
  protected readonly busy = signal(false);

  protected errorMessage(): string {
    const failure = this.documents.error();
    return toAppError(failure?.cause ?? failure).message;
  }

  protected languageLabel(code: string): string {
    return code === 'de' ? 'Deutsch' : code === 'en' ? 'English' : code;
  }

  protected rename(doc: DocumentSummary): void {
    this.dialog
      .open<RenameDialog, { title: string }, string>(RenameDialog, { data: { title: doc.title }, width: '28rem' })
      .afterClosed()
      .pipe(
        filter((title): title is string => !!title && title !== doc.title),
        switchMap((title) => this.api.rename(doc.id, title)),
      )
      .subscribe({
        next: () => this.documents.reload(),
        error: (failure: unknown) => this.notify(toAppError(failure).message),
      });
  }

  protected delete(doc: DocumentSummary): void {
    this.dialog
      .open<ConfirmDeleteDialog, { title: string }, boolean>(ConfirmDeleteDialog, { data: { title: doc.title } })
      .afterClosed()
      .pipe(
        filter((confirmed) => confirmed === true),
        switchMap(() => this.api.remove(doc.id)),
      )
      .subscribe({
        next: () => this.documents.reload(),
        error: (failure: unknown) => {
          const error = toAppError(failure);
          this.notify(error.message);
          // The document may already be gone (another tab); refresh either way.
          if (error.status === 404) this.documents.reload();
        },
      });
  }

  protected logout(): void {
    this.account.logout().subscribe({
      next: () => {
        this.session.clear();
        void this.router.navigate(['/login']);
      },
      error: (failure: unknown) => this.notify(toAppError(failure).message),
    });
  }

  private notify(message: string): void {
    this.snackBar.open(message, 'Dismiss', { duration: 6000 });
  }
}
