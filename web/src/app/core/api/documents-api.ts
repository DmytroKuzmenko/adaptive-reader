import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { CreatedDocument, DocumentDetail, DocumentSummary, Progress, SaveProgressRequest, Section } from './api-types';

/** Thin HTTP wrapper over `/api/documents`. Errors surface as HttpErrorResponse; map them with `toAppError`. */
@Injectable({ providedIn: 'root' })
export class DocumentsApi {
  private readonly http = inject(HttpClient);

  list(): Observable<DocumentSummary[]> {
    return this.http.get<DocumentSummary[]>('/api/documents');
  }

  get(documentId: string): Observable<DocumentDetail> {
    return this.http.get<DocumentDetail>(`/api/documents/${documentId}`);
  }

  getSection(documentId: string, sectionId: string): Observable<Section> {
    return this.http.get<Section>(`/api/documents/${documentId}/sections/${sectionId}`);
  }

  create(request: { language: 'de' | 'en'; title: string; text: string }): Observable<CreatedDocument> {
    // An empty title means "use the first line of the text".
    return this.http.post<CreatedDocument>('/api/documents', {
      language: request.language,
      title: request.title.trim() || null,
      text: request.text,
    });
  }

  /**
   * Uploads an EPUB (MVP_SPEC S1a). An empty language lets the server use the book's own; an empty title uses the
   * book's title. `X-Requested-With` is required by the API for this multipart endpoint (CSRF, ARCHITECTURE §8).
   */
  importEpub(request: { file: File; language: '' | 'de' | 'en'; title: string }): Observable<CreatedDocument> {
    const form = new FormData();
    form.append('file', request.file, request.file.name);
    if (request.language) form.append('language', request.language);
    if (request.title.trim()) form.append('title', request.title.trim());
    return this.http.post<CreatedDocument>('/api/documents/epub', form, {
      headers: { 'X-Requested-With': 'XMLHttpRequest' },
    });
  }

  rename(documentId: string, title: string): Observable<DocumentSummary> {
    return this.http.patch<DocumentSummary>(`/api/documents/${documentId}`, { title });
  }

  remove(documentId: string): Observable<void> {
    return this.http.delete<void>(`/api/documents/${documentId}`);
  }

  /** `keepalive` lets the request finish when the page is being hidden or closed. */
  saveProgress(documentId: string, position: SaveProgressRequest): Observable<Progress> {
    return this.http.put<Progress>(`/api/documents/${documentId}/progress`, position, { keepalive: true });
  }
}
