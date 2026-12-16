/** Splits a sentence around the first occurrence of the surface form, for showing it emphasised. */
export function splitAround(sentence: string, surfaceForm: string): { before: string; match: string; after: string } {
  const at = surfaceForm ? sentence.indexOf(surfaceForm) : -1;
  return at < 0
    ? { before: sentence, match: '', after: '' }
    : { before: sentence.slice(0, at), match: surfaceForm, after: sentence.slice(at + surfaceForm.length) };
}
