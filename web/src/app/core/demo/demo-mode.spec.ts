import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { App } from '../../app';
import { DemoMode } from './demo-mode';

function setup() {
  TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting(), provideRouter([])] });
  return { demo: TestBed.inject(DemoMode), http: TestBed.inject(HttpTestingController) };
}

describe('DemoMode (MVP_SPEC S17)', () => {
  it('asks once and remembers the answer', () => {
    const { demo, http } = setup();
    demo.load().subscribe();
    http.expectOne('/api/demo').flush({ enabled: true, repositoryUrl: 'https://example.test/repo' });
    demo.load().subscribe();

    http.expectNone('/api/demo');
    expect(demo.enabled()).toBe(true);
    expect(demo.repositoryUrl()).toBe('https://example.test/repo');
  });

  it('behaves as a normal instance when the question fails', () => {
    const { demo, http } = setup();
    demo.load().subscribe();
    http.expectOne('/api/demo').flush(null, { status: 500, statusText: 'Error' });

    expect(demo.enabled()).toBe(false);
  });

  it('shows the banner with the repository link only in the demo', () => {
    const { http } = setup();
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    http.expectOne('/api/demo').flush({ enabled: true, repositoryUrl: 'https://example.test/repo' });
    fixture.detectChanges();

    const banner = (fixture.nativeElement as HTMLElement).querySelector('.demo-banner');
    expect(banner?.textContent).toContain('read-only');
    expect(banner?.querySelector('a')?.getAttribute('href')).toBe('https://example.test/repo');
  });
});
