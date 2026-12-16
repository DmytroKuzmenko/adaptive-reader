import { Component, inject, signal } from '@angular/core';
import { MatButtonModule } from '@angular/material/button';
import { MatButtonToggleModule } from '@angular/material/button-toggle';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatIconModule } from '@angular/material/icon';
import { MatInputModule } from '@angular/material/input';
import { MatProgressBarModule } from '@angular/material/progress-bar';
import { MatToolbarModule } from '@angular/material/toolbar';
import { RouterLink } from '@angular/router';
import { Subject, debounceTime, distinctUntilChanged } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { VocabularyListItem, VocabularyStatus } from '../../core/api/api-types';
import { VocabularyApi, VocabularyQuery } from '../../core/api/vocabulary-api';
import { toAppError } from '../../core/errors/problem-details';

export const PAGE_SIZE = 50;
export const SEARCH_DEBOUNCE_MS = 300;

/** MVP_SPEC S11 and W5: saved words and phrases, newest first, with language, status, and search filters. */
@Component({
  selector: 'app-vocabulary-list-page',
  imports: [
    MatButtonModule,
    MatButtonToggleModule,
    MatFormFieldModule,
    MatIconModule,
    MatInputModule,
    MatProgressBarModule,
    MatToolbarModule,
    RouterLink,
  ],
  templateUrl: './vocabulary-list-page.html',
  styleUrl: './vocabulary-list-page.scss',
})
export class VocabularyListPage {
  private readonly api = inject(VocabularyApi);

  protected readonly language = signal<'' | 'de' | 'en'>('');
  protected readonly status = signal<'' | VocabularyStatus>('');
  protected readonly search = signal('');

  protected readonly items = signal<VocabularyListItem[]>([]);
  protected readonly total = signal(0);
  protected readonly loading = signal(false);
  protected readonly error = signal<string | undefined>(undefined);
  private page = 1;
  private request = 0;

  private readonly searchInput = new Subject<string>();

  constructor() {
    this.searchInput.pipe(debounceTime(SEARCH_DEBOUNCE_MS), distinctUntilChanged(), takeUntilDestroyed()).subscribe((value) => {
      this.search.set(value);
      this.reload();
    });
    this.reload();
  }

  protected setLanguage(value: '' | 'de' | 'en'): void {
    this.language.set(value);
    this.reload();
  }

  protected setStatus(value: '' | VocabularyStatus): void {
    this.status.set(value);
    this.reload();
  }

  protected onSearch(value: string): void {
    this.searchInput.next(value);
  }

  protected loadMore(): void {
    this.load(this.page + 1, true);
  }

  protected reload(): void {
    this.load(1, false);
  }

  protected languageLabel(code: string): string {
    return code === 'de' ? 'DE' : 'EN';
  }

  private load(page: number, append: boolean): void {
    const query: VocabularyQuery = { language: this.language(), status: this.status(), search: this.search(), page, pageSize: PAGE_SIZE };
    // Only the newest request may write the list: a slow answer for an old filter must not overwrite a new one.
    const request = ++this.request;
    this.loading.set(true);
    this.error.set(undefined);
    this.api.list(query).subscribe({
      next: (result) => {
        if (request !== this.request) return;
        this.page = result.page;
        this.total.set(result.total);
        this.items.update((items) => (append ? [...items, ...result.items] : result.items));
        this.loading.set(false);
      },
      error: (failure: unknown) => {
        if (request !== this.request) return;
        this.error.set(toAppError(failure).message);
        this.loading.set(false);
      },
    });
  }
}
