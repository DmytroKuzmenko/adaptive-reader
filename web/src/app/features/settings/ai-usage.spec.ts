import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { AiUsage } from '../../core/api/api-types';
import { AiUsagePanel, utcMonth } from './ai-usage';

async function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  const fixture = TestBed.createComponent(AiUsagePanel);
  fixture.detectChanges();
  const http = TestBed.inject(HttpTestingController);
  const request = () => http.expectOne((r) => r.url === '/api/me/ai-usage');
  const respond = async (body: AiUsage, pending = request()) => {
    pending.flush(body);
    await fixture.whenStable();
    fixture.detectChanges();
  };
  return { fixture, http, request, respond, el: fixture.nativeElement as HTMLElement };
}

describe('AiUsagePanel (MVP_SPEC S16)', () => {
  it('asks for the current UTC month and shows one row per model', async () => {
    const { request, respond, el } = await setup();
    const pending = request();
    expect(pending.request.params.get('month')).toBe(utcMonth(new Date()));

    await respond({
      month: '2026-12',
      items: [
        { feature: 'explanations', model: 'model-a', providerCalls: 12, cacheHits: 30, inputTokens: 4800, outputTokens: 1500, estimatedCostUsd: 0.0123, latencyP50Ms: 2100, latencyP95Ms: 4800 },
      ],
      estimatedCostUsd: 0.0123,
      costComplete: true,
    }, pending);

    const cells = Array.from(el.querySelectorAll('tbody td')).map((td) => td.textContent?.trim());
    expect(cells).toEqual(['explanations', 'model-a', '12', '30', '4,800 / 1,500', '2,100 ms / 4,800 ms', '$0.0123']);
    expect(el.textContent).not.toContain('incomplete');
  });

  it('says when a model has no price and the total is incomplete', async () => {
    const { respond, el } = await setup();
    await respond({
      month: '2026-12',
      items: [{ feature: 'explanations', model: 'unpriced', providerCalls: 1, cacheHits: 0, inputTokens: 10, outputTokens: 5, estimatedCostUsd: null, latencyP50Ms: 900, latencyP95Ms: 900 }],
      estimatedCostUsd: 0,
      costComplete: false,
    });

    expect(el.textContent).toContain('no price');
    expect(el.textContent).toContain('incomplete');
  });

  it('shows characters for speech', async () => {
    const { respond, el } = await setup();
    await respond({
      month: '2026-12',
      items: [{ feature: 'speech', model: 'tts-rt-v2', providerCalls: 3, cacheHits: 9, inputTokens: 120, outputTokens: 0, estimatedCostUsd: null, latencyP50Ms: 700, latencyP95Ms: 900 }],
      estimatedCostUsd: 0,
      costComplete: false,
    });

    expect(el.textContent).toContain('120 chars');
  });

  it('shows an empty month', async () => {
    const { respond, el } = await setup();
    await respond({ month: '2026-12', items: [], estimatedCostUsd: 0, costComplete: true });

    expect(el.textContent).toContain('No AI calls in this month.');
  });

  it('utcMonth pads the month', () => {
    expect(utcMonth(new Date(Date.UTC(2026, 2, 31, 23, 0)))).toBe('2026-03');
  });
});
