/** Languages offered directly; anything else is entered as a language tag. */
export const LANGUAGE_CHOICES = [
  { code: 'en', label: 'English' },
  { code: 'de', label: 'Deutsch' },
  { code: 'uk', label: 'Українська' },
  { code: 'ru', label: 'Русский' },
] as const;

export const OTHER = 'other';

const TAG = /^[a-z]{2,3}(-[a-z0-9]{2,8})*$/;

/** Mirrors the server rule (MVP_SPEC S15): a BCP-47 language tag of 2 to 10 characters. The server stays authoritative. */
export function normalizeLanguageTag(value: string): string | undefined {
  const tag = value.trim().toLowerCase();
  return tag.length >= 2 && tag.length <= 10 && TAG.test(tag) ? tag : undefined;
}

/** The select entry that represents a stored language: itself if offered, otherwise "other". */
export function choiceFor(code: string): string {
  return LANGUAGE_CHOICES.some((choice) => choice.code === code) ? code : OTHER;
}
