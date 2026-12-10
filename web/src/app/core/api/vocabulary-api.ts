import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { SaveVocabularyResponse } from './api-types';

/** Thin HTTP wrapper over `/api/vocabulary`. */
@Injectable({ providedIn: 'root' })
export class VocabularyApi {
  private readonly http = inject(HttpClient);

  save(request: {
    language: string;
    headword: string;
    surfaceForm: string;
    sentenceId: string;
    note: string;
  }): Observable<SaveVocabularyResponse> {
    return this.http.post<SaveVocabularyResponse>('/api/vocabulary', { ...request, note: request.note.trim() || null });
  }
}
