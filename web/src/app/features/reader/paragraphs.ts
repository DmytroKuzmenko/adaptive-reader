import { Sentence } from '../../core/api/api-types';

export interface Paragraph {
  index: number;
  sentences: Sentence[];
}

/** Groups a section's sentences into paragraphs by `paragraphIndex`, keeping sentence order. */
export function groupParagraphs(sentences: readonly Sentence[]): Paragraph[] {
  const paragraphs: Paragraph[] = [];
  for (const sentence of [...sentences].sort((a, b) => a.order - b.order)) {
    const last = paragraphs.at(-1);
    if (last && last.index === sentence.paragraphIndex) {
      last.sentences.push(sentence);
    } else {
      paragraphs.push({ index: sentence.paragraphIndex, sentences: [sentence] });
    }
  }
  return paragraphs;
}
