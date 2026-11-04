import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { DocumentDetail, DocumentSummary, Section } from './api-types';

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
}
