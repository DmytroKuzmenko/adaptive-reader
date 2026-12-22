import { Component, inject } from '@angular/core';
import { RouterOutlet } from '@angular/router';
import { DemoMode } from './core/demo/demo-mode';

@Component({
  selector: 'app-root',
  imports: [RouterOutlet],
  template: `
    @if (demo.enabled()) {
      <div class="demo-banner" role="note">
        <strong>Demo</strong> · read-only; explanations and audio are pre-generated for the underlined words.
        @if (demo.repositoryUrl(); as url) {
          <a [href]="url" target="_blank" rel="noopener">Source on GitHub</a>
        }
      </div>
    }
    <router-outlet />
  `,
  styles: `
    .demo-banner {
      padding: 6px 16px;
      font: var(--mat-sys-body-small);
      background: var(--mat-sys-tertiary-container);
      color: var(--mat-sys-on-tertiary-container);
      text-align: center;
    }
    .demo-banner a {
      color: inherit;
      margin-left: 8px;
    }
  `,
})
export class App {
  protected readonly demo = inject(DemoMode);

  constructor() {
    this.demo.load().subscribe();
  }
}
