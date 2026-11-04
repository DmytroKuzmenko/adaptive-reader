import { DecimalPipe } from '@angular/common';
import { Component, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatListModule } from '@angular/material/list';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { RouterLink } from '@angular/router';
import { DocumentsApi } from '../../core/api/documents-api';
import { toAppError } from '../../core/errors/problem-details';

@Component({
  selector: 'app-library-page',
  imports: [DecimalPipe, MatButtonModule, MatListModule, MatProgressBarModule, MatToolbarModule, RouterLink],
  templateUrl: './library-page.html',
  styleUrl: './library-page.scss',
})
export class LibraryPage {
  private readonly api = inject(DocumentsApi);

  protected readonly documents = rxResource({ stream: () => this.api.list() });

  protected errorMessage(): string {
    return toAppError(this.documents.error()?.cause ?? this.documents.error()).message;
  }

  protected languageLabel(code: string): string {
    return code === 'de' ? 'Deutsch' : code === 'en' ? 'English' : code;
  }
}
