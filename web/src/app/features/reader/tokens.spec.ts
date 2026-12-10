import { expandToTokens, segmentSentence, tokenize } from './tokens';

const words = (text: string) => tokenize(text).map((t) => text.slice(t.start, t.end));

describe('tokenize (MVP_SPEC S9)', () => {
  it('keeps apostrophes and hyphens inside tokens and leaves punctuation out', () => {
    expect(words('„Don’t go,“ said Baden-Württemberg’s Dr. Müller.')).toEqual([
      'Don’t',
      'go',
      'said',
      'Baden-Württemberg’s',
      'Dr',
      'Müller',
    ]);
  });

  it('starts tokens with letters or digits only', () => {
    expect(words("-Haus 'quoted' 3D-Drucker am 3. Mai")).toEqual(['Haus', "quoted'", '3D-Drucker', 'am', '3', 'Mai']);
  });

  it('keeps combining marks in a token', () => {
    expect(words('Café au lait')).toEqual(['Café', 'au', 'lait']);
  });
});

describe('segmentSentence', () => {
  it('reproduces the sentence exactly and marks only words as words', () => {
    const text = 'Er ging, schnell – nach Hause.';
    const segments = segmentSentence(text);

    expect(segments.map((s) => s.text).join('')).toBe(text);
    expect(segments.filter((s) => s.word).map((s) => s.text)).toEqual(['Er', 'ging', 'schnell', 'nach', 'Hause']);
    expect(segments.every((s) => text.slice(s.start, s.end) === s.text)).toBe(true);
  });

  it('marks every occurrence of a saved surface form, case-sensitively, including the spaces inside a phrase', () => {
    const segments = segmentSentence('Haus und haus und zur Schule gehen.', ['Haus', 'zur Schule']);
    const saved = segments.filter((s) => s.saved).map((s) => s.text);

    expect(saved).toEqual(['Haus', 'zur', ' ', 'Schule']);
  });
});

describe('expandToTokens', () => {
  const text = 'Er ging, schnell nach Hause.';

  it('expands a partial selection to whole tokens', () => {
    expect(text.slice(...range(expandToTokens(text, 4, 12)))).toBe('ging, schnell');
  });

  it('trims punctuation and spaces around the selection', () => {
    expect(text.slice(...range(expandToTokens(text, 7, 17)))).toBe('schnell');
  });

  it('accepts reversed offsets and clamps to the text', () => {
    expect(text.slice(...range(expandToTokens(text, 100, 22)))).toBe('Hause');
  });

  it('returns null for a selection of punctuation or whitespace only', () => {
    expect(expandToTokens(text, 7, 9)).toBeNull();
  });
});

function range(r: { start: number; end: number } | null): [number, number] {
  if (!r) throw new Error('expected a range');
  return [r.start, r.end];
}
