import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { Encounter, SaveVocabularyResponse, VocabularyItem, VocabularyPage, VocabularyStatus } from './api-types';

export interface VocabularyQuery {
  language?: 'de' | 'en' | '';
  status?: VocabularyStatus | '';
  search?: string;
  page?: number;
  pageSize?: number;
}

/** Thin HTTP wrapper over `/api/vocabulary` (MVP_SPEC S10, S11). */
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

  list(query: VocabularyQuery): Observable<VocabularyPage> {
    let params = new HttpParams();
    for (const [key, value] of Object.entries(query)) {
      if (value !== undefined && value !== '') params = params.set(key, String(value).trim());
    }
    return this.http.get<VocabularyPage>('/api/vocabulary', { params });
  }

  get(id: string): Observable<VocabularyItem> {
    return this.http.get<VocabularyItem>(`/api/vocabulary/${id}`);
  }

  update(id: string, change: { status?: VocabularyStatus; headword?: string }): Observable<VocabularyItem> {
    return this.http.patch<VocabularyItem>(`/api/vocabulary/${id}`, change);
  }

  remove(id: string): Observable<void> {
    return this.http.delete<void>(`/api/vocabulary/${id}`);
  }

  updateEncounter(id: string, encounterId: string, note: string): Observable<Encounter> {
    return this.http.patch<Encounter>(`/api/vocabulary/${id}/encounters/${encounterId}`, { note });
  }

  removeEncounter(id: string, encounterId: string): Observable<void> {
    return this.http.delete<void>(`/api/vocabulary/${id}/encounters/${encounterId}`);
  }
}
