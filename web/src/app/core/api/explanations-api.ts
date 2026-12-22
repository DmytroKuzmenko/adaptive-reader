import { HttpClient, HttpErrorResponse, HttpEventType } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, catchError, concatMap, from, throwError } from 'rxjs';
import { Explanation, ExplanationKind, ExplanationStreamEvent } from './api-types';
import { parseSse } from './sse';

export interface ExplainRequest {
  sentenceId: string;
  selectedText: string;
  kind: ExplanationKind;
  regenerate?: boolean;
}

/**
 * `/api/explanations`. The stream goes through HttpClient (download progress with the partial text) so the 401
 * interceptor and cookies work as for every other call.
 */
@Injectable({ providedIn: 'root' })
export class ExplanationsApi {
  private readonly http = inject(HttpClient);

  stream(request: ExplainRequest): Observable<ExplanationStreamEvent> {
    let consumed = 0;
    return this.http
      .post('/api/explanations/stream', request, { observe: 'events', reportProgress: true, responseType: 'text' })
      .pipe(
        concatMap((event) => {
          const text =
            event.type === HttpEventType.DownloadProgress
              ? (event.partialText ?? '')
              : event.type === HttpEventType.Response
                ? (event.body ?? '')
                : undefined;
          if (text === undefined) return from([]);
          const messages = parseSse(text);
          const fresh = messages.slice(consumed);
          consumed = messages.length;
          return from(fresh.map((m) => toEvent(m.event, m.data)).filter((e): e is ExplanationStreamEvent => !!e));
        }),
        // Validation errors arrive as ProblemDetails text because the response type is text.
        catchError((error: unknown) => throwError(() => withJsonBody(error))),
      );
  }
}

function toEvent(name: string, data: string): ExplanationStreamEvent | undefined {
  const payload = JSON.parse(data) as Record<string, unknown>;
  switch (name) {
    case 'field':
      return { type: 'field', name: String(payload['name']), value: (payload['value'] as string | null) ?? null };
    case 'reset':
      return { type: 'reset' };
    case 'done':
      return { type: 'done', explanation: payload as unknown as Explanation };
    case 'error':
      return { type: 'error', code: String(payload['code']), message: String(payload['message']) };
    default:
      return undefined;
  }
}

function withJsonBody(error: unknown): unknown {
  if (!(error instanceof HttpErrorResponse) || typeof error.error !== 'string') return error;
  try {
    return new HttpErrorResponse({
      error: JSON.parse(error.error) as unknown,
      headers: error.headers,
      status: error.status,
      statusText: error.statusText,
      url: error.url ?? undefined,
    });
  } catch {
    return error;
  }
}
