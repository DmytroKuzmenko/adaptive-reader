import { Injectable, computed, signal } from '@angular/core';

export type FontSizeStep = 'small' | 'medium' | 'large';

export const FONT_SIZE_STORAGE_KEY = 'adaptive-reader.font-size';

/** Rem value of the reading text for each step (MVP_SPEC S6: three steps). */
export const FONT_SIZE_REM: Record<FontSizeStep, number> = { small: 1, medium: 1.2, large: 1.45 };

export const FONT_SIZE_STEPS: readonly FontSizeStep[] = ['small', 'medium', 'large'];

export function parseFontSize(value: string | null): FontSizeStep {
  return FONT_SIZE_STEPS.find((step) => step === value) ?? 'medium';
}

/** Reader font size, remembered in local storage only. Storage may be unavailable; the setting then lasts for the session. */
@Injectable({ providedIn: 'root' })
export class FontSizeSetting {
  private readonly step = signal<FontSizeStep>(parseFontSize(read()));

  readonly current = this.step.asReadonly();
  readonly rem = computed(() => FONT_SIZE_REM[this.step()]);

  set(step: FontSizeStep): void {
    this.step.set(step);
    try {
      localStorage.setItem(FONT_SIZE_STORAGE_KEY, step);
    } catch {
      // Private mode or blocked storage: keep the in-memory value.
    }
  }
}

function read(): string | null {
  try {
    return localStorage.getItem(FONT_SIZE_STORAGE_KEY);
  } catch {
    return null;
  }
}
