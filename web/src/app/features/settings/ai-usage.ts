import { DecimalPipe } from '@angular/common';
import { Component, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { MatButtonModule } from '@angular/material/button';
import { MatFormFieldModule } from '@angular/material/form-field';
import { MatInputModule } from '@angular/material/input';
import { AccountApi } from '../../core/api/account-api';
import { toAppError } from '../../core/errors/problem-details';

/** `YYYY-MM` of a date in UTC, the month the API groups by. */
export function utcMonth(date: Date): string {
  return `${date.getUTCFullYear()}-${String(date.getUTCMonth() + 1).padStart(2, '0')}`;
}

/** MVP_SPEC S16: what the AI cost this month, how often storage answered instead of the model, and how fast it was. */
@Component({
  selector: 'app-ai-usage',
  imports: [DecimalPipe, MatButtonModule, MatFormFieldModule, MatInputModule],
  template: `
    <h2 class="heading">AI usage</h2>
    <mat-form-field class="month">
      <mat-label>Month</mat-label>
      <input matInput type="month" [value]="month()" (change)="setMonth($any($event.target).value)" />
    </mat-form-field>

    @if (usage.error()) {
      <p class="problem" role="alert">{{ errorMessage() }}</p>
    } @else if (usage.hasValue()) {
      @if (usage.value().items.length === 0) {
        <p class="empty">No AI calls in this month.</p>
      } @else {
        <div class="scroll">
          <table class="usage">
            <thead>
              <tr>
                <th scope="col">Feature</th>
                <th scope="col">Model</th>
                <th scope="col">Calls</th>
                <th scope="col">Cached</th>
                <th scope="col">Tokens in / out</th>
                <th scope="col">Latency p50 / p95</th>
                <th scope="col">Cost</th>
              </tr>
            </thead>
            <tbody>
              @for (item of usage.value().items; track item.feature + item.model) {
                <tr>
                  <td>{{ item.feature }}</td>
                  <td>{{ item.model }}</td>
                  <td>{{ item.providerCalls }}</td>
                  <td>{{ item.cacheHits }}</td>
                  <td>
                    @if (item.feature === 'speech') {
                      {{ item.inputTokens | number }} chars
                    } @else {
                      {{ item.inputTokens | number }} / {{ item.outputTokens | number }}
                    }
                  </td>
                  <td>{{ ms(item.latencyP50Ms) }} / {{ ms(item.latencyP95Ms) }}</td>
                  <td>{{ item.estimatedCostUsd === null ? 'no price' : '$' + (item.estimatedCostUsd | number: '1.4-4') }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
        <p class="total">
          Estimated total: <strong>\${{ usage.value().estimatedCostUsd | number: '1.4-4' }}</strong>
          @if (!usage.value().costComplete) {
            <span class="hint"> (incomplete: some models have no configured price)</span>
          }
        </p>
        <p class="hint">Estimates from token counts and the configured price table; the provider's invoice is authoritative.</p>
      }
    }
  `,
  styles: `
    .heading {
      font: var(--mat-sys-title-medium);
      margin: 24px 0 8px;
    }
    .month {
      width: 12rem;
    }
    .scroll {
      overflow-x: auto;
    }
    .usage {
      border-collapse: collapse;
      width: 100%;
      font: var(--mat-sys-body-medium);
    }
    th,
    td {
      text-align: left;
      padding: 6px 8px;
      border-bottom: 1px solid var(--mat-sys-outline-variant);
      white-space: nowrap;
    }
    .hint,
    .empty {
      color: var(--mat-sys-on-surface-variant);
      font: var(--mat-sys-body-small);
    }
    .problem {
      color: var(--mat-sys-error);
    }
  `,
})
export class AiUsagePanel {
  private readonly api = inject(AccountApi);

  protected readonly month = signal(utcMonth(new Date()));
  protected readonly usage = rxResource({ params: () => this.month(), stream: ({ params }) => this.api.aiUsage(params) });

  protected setMonth(value: string): void {
    if (/^\d{4}-\d{2}$/.test(value)) this.month.set(value);
  }

  protected ms(value: number | null): string {
    return value === null ? '–' : `${value.toLocaleString('en')} ms`;
  }

  protected errorMessage(): string {
    const failure = this.usage.error();
    return toAppError(failure?.cause ?? failure).message;
  }
}
