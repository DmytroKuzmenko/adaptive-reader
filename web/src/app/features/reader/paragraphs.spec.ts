import { Sentence } from '../../core/api/api-types';
import { groupParagraphs } from './paragraphs';

const s = (order: number, paragraphIndex: number): Sentence => ({
  id: `id-${order}`,
  order,
  paragraphIndex,
  text: `Sentence ${order}.`,
});

describe('groupParagraphs', () => {
  it('returns no paragraphs for no sentences', () => {
    expect(groupParagraphs([])).toEqual([]);
  });

  it('groups consecutive sentences by paragraph index in sentence order', () => {
    const result = groupParagraphs([s(2, 1), s(0, 0), s(1, 0), s(3, 2)]);
    expect(result.map((p) => p.sentences.map((x) => x.order))).toEqual([[0, 1], [2], [3]]);
    expect(result.map((p) => p.index)).toEqual([0, 1, 2]);
  });
});
