import { AbstractControl, ValidationErrors } from '@angular/forms';

// Limits from MVP_SPEC S1; the API enforces them again.
export const MAX_TITLE_LENGTH = 200;
export const MAX_TEXT_LENGTH = 1_000_000;

export function notBlank(control: AbstractControl<string | null>): ValidationErrors | null {
  return (control.value ?? '').trim().length === 0 ? { blank: true } : null;
}
