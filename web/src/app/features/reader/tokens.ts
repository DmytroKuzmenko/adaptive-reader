/**
 * Client-side tokenisation and selection rules from MVP_SPEC S9. Offsets are UTF-16 indexes into the sentence text,
 * which is what the DOM selection APIs report.
 */

export interface TextRange {
  start: number;
  end: number;
}

/** A piece of a rendered sentence: a word token or the text between tokens. Concatenated, they are the sentence. */
export interface Segment extends TextRange {
  text: string;
  word: boolean;
  /** Part of a surface form saved from this sentence (MVP_SPEC S11 reader marking). */
  saved: boolean;
}

/** A maximal run of letters, marks, digits, apostrophes, and hyphens that starts with a letter or digit. */
const TOKEN = /[\p{L}\p{N}][\p{L}\p{M}\p{N}'’-]*/gu;

export function tokenize(text: string): TextRange[] {
  return Array.from(text.matchAll(TOKEN), (m) => ({ start: m.index, end: m.index + m[0].length }));
}

/** Every occurrence of every surface form (ordinal, case-sensitive), as the API validated them. */
export function savedRanges(text: string, surfaceForms: readonly string[]): TextRange[] {
  const ranges: TextRange[] = [];
  for (const form of surfaceForms) {
    if (!form) continue;
    for (let at = text.indexOf(form); at >= 0; at = text.indexOf(form, at + form.length)) {
      ranges.push({ start: at, end: at + form.length });
    }
  }
  return ranges;
}

export function segmentSentence(text: string, surfaceForms: readonly string[] = []): Segment[] {
  const ranges = savedRanges(text, surfaceForms);
  const covered = (start: number, end: number) => ranges.some((r) => r.start <= start && end <= r.end);
  const segments: Segment[] = [];
  let at = 0;
  const push = (start: number, end: number, word: boolean) =>
    segments.push({ start, end, text: text.slice(start, end), word, saved: covered(start, end) });
  for (const token of tokenize(text)) {
    if (token.start > at) push(at, token.start, false);
    push(token.start, token.end, true);
    at = token.end;
  }
  if (at < text.length) push(at, text.length, false);
  return segments;
}

/**
 * Expands a raw selection inside one sentence to whole tokens, dropping punctuation and whitespace around them.
 * Returns null when the selection touches no token (only punctuation or spaces).
 */
export function expandToTokens(text: string, start: number, end: number): TextRange | null {
  const from = Math.max(0, Math.min(start, end));
  const to = Math.min(text.length, Math.max(start, end));
  const touched = tokenize(text).filter((t) => t.start < to && t.end > from);
  if (touched.length === 0) return null;
  return { start: touched[0].start, end: touched[touched.length - 1].end };
}
