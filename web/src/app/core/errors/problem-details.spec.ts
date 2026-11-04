import { HttpErrorResponse } from '@angular/common/http';
import { toAppError } from './problem-details';

const failure = (status: number, error: unknown) => new HttpErrorResponse({ status, error });

describe('toAppError', () => {
  it('uses the stable code and a friendly message for known codes', () => {
    const result = toAppError(failure(404, { title: 'Document not found.', status: 404, code: 'document_not_found' }));
    expect(result).toEqual({ code: 'document_not_found', message: 'This document was not found.', status: 404 });
  });

  it('keeps an unknown code and falls back to the ProblemDetails title', () => {
    const result = toAppError(failure(409, { title: 'Already exists.', code: 'some_new_code' }));
    expect(result.code).toBe('duplicate_document');
    expect(result.message).toBe('Already exists.');
  });

  it('keeps the existing document id of a duplicate', () => {
    const result = toAppError(failure(409, { code: 'duplicate_document', documentId: 'abc' }));
    expect(result).toEqual({
      code: 'duplicate_document',
      message: 'This text is already in your library.',
      status: 409,
      documentId: 'abc',
    });
  });

  it('derives a code from the status when the body has none', () => {
    expect(toAppError(failure(404, { title: 'Not Found' })).code).toBe('not_found');
    expect(toAppError(failure(400, null)).code).toBe('validation_failed');
    expect(toAppError(failure(500, 'boom')).code).toBe('internal_error');
  });

  it('reports a network problem for status 0', () => {
    const result = toAppError(new HttpErrorResponse({ status: 0, error: new ProgressEvent('error') }));
    expect(result.code).toBe('network');
  });

  it('handles values that are not HTTP errors', () => {
    expect(toAppError(new Error('x')).code).toBe('unknown');
  });
});
