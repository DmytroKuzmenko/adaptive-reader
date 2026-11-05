import { HttpErrorResponse } from '@angular/common/http';

/** An API failure reduced to what the UI needs: a stable code and a message safe to show. */
export interface AppError {
  /** The `code` extension of the ProblemDetails, or a client-side code (`network`, `unknown`). */
  code: string;
  message: string;
  status: number;
  /** Set on `duplicate_document`: the document that already has this text. */
  documentId?: string;
}

const FALLBACK: Record<string, string> = {
  document_not_found: 'This document was not found.',
  section_not_found: 'This section was not found.',
  database_unavailable: 'The service is temporarily unavailable. Please try again.',
  duplicate_document: 'This text is already in your library.',
  unauthorized: 'Your session has ended. Please sign in again.',
  invalid_credentials: 'The password is not correct.',
  too_many_requests: 'Too many attempts. Wait a minute and try again.',
  invalid_explanation_language: 'Enter a language code such as en, de, uk or pt-br.',
  not_initialized: 'The server is not set up yet. Run the migration step from the deployment guide.',
  cross_site_request: 'The request was blocked because it came from another site.',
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
