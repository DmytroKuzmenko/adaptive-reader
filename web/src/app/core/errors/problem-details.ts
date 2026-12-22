import { HttpErrorResponse } from '@angular/common/http';

/** An API failure reduced to what the UI needs: a stable code and a message safe to show. */
export interface AppError {
  /** The `code` extension of the ProblemDetails, or a client-side code (`network`, `unknown`). */
  code: string;
  message: string;
  status: number;
  /** Set on `duplicate_document`: the document that already has this text. */
  documentId?: string;
  /** Set on `headword_taken`: the item that already has this headword. */
  vocabularyItemId?: string;
}

const FALLBACK: Record<string, string> = {
  document_not_found: 'This document was not found.',
  section_not_found: 'This section was not found.',
  database_unavailable: 'The service is temporarily unavailable. Please try again.',
  duplicate_document: 'This text is already in your library.',
  invalid_credentials: 'Wrong password.',
  rate_limited: 'Too many attempts. Wait a minute and try again.',
  unauthenticated: 'Your session has ended. Please sign in again.',
  invalid_explanation_language: 'This language is not supported.',
  demo_read_only: 'This is a read-only demo. Run your own instance to import texts and save words.',
  speech_unavailable: 'Pronunciation is unavailable right now. Try again.',
  epub_invalid: 'This file cannot be read as an EPUB book. Books with DRM are not supported.',
  file_too_large: 'The file is larger than 20 MB.',
  network: 'Cannot reach the server. Check your connection and try again.',
};

/** Maps an HttpClient error (ProblemDetails with a stable `code`, or anything else) to an {@link AppError}. */
export function toAppError(error: unknown): AppError {
  if (!(error instanceof HttpErrorResponse)) {
    return { code: 'unknown', message: 'Something went wrong.', status: 0 };
  }
  if (error.status === 0) {
    return { code: 'network', message: FALLBACK['network'], status: 0 };
  }

  const body: unknown = error.error;
  if (typeof body === 'object' && body !== null) {
    const record = body as Record<string, unknown>;
    const code = typeof record['code'] === 'string' ? record['code'] : defaultCode(error.status);
    const title = typeof record['title'] === 'string' && record['title'] ? record['title'] : undefined;
    const result: AppError = {
      code,
      message: FALLBACK[code] ?? title ?? genericMessage(error.status),
      status: error.status,
    };
    if (typeof record['documentId'] === 'string') result.documentId = record['documentId'];
    if (typeof record['vocabularyItemId'] === 'string') result.vocabularyItemId = record['vocabularyItemId'];
    return result;
  }
  return { code: defaultCode(error.status), message: genericMessage(error.status), status: error.status };
}

function defaultCode(status: number): string {
  if (status === 400) return 'validation_failed';
  if (status === 404) return 'not_found';
  return status >= 500 ? 'internal_error' : 'request_failed';
}

function genericMessage(status: number): string {
  return status >= 500 ? 'The server had a problem. Please try again.' : 'The request could not be completed.';
}
