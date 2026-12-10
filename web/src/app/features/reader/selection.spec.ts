import { phraseFromSelection, wordFromTarget } from './selection';
import { segmentSentence } from './tokens';

/** Renders sentences like the reader template does: segments with data-start inside a sentence span. */
function render(sentences: Record<string, string>): HTMLElement {
  const root = document.createElement('article');
  for (const [id, text] of Object.entries(sentences)) {
    const span = document.createElement('span');
    span.dataset['sentenceId'] = id;
    for (const segment of segmentSentence(text)) {
      const piece = document.createElement('span');
      piece.dataset['start'] = String(segment.start);
      if (segment.word) piece.className = 'w';
      piece.textContent = segment.text;
      span.append(piece);
    }
    root.append(span, document.createTextNode(' '));
  }
  document.body.replaceChildren(root);
  return root;
}

function select(start: [Node, number], end: [Node, number]): Selection {
  const selection = window.getSelection()!;
  const range = document.createRange();
  range.setStart(...start);
  range.setEnd(...end);
  selection.removeAllRanges();
  selection.addRange(range);
  return selection;
}

const textOf = (root: HTMLElement, sentence: string, word: string) =>
  Array.from(root.querySelectorAll(`[data-sentence-id="${sentence}"] span`)).find((s) => s.textContent === word)!.firstChild!;

describe('phraseFromSelection (MVP_SPEC S9)', () => {
  it('expands a selection inside one sentence to whole tokens', () => {
    const root = render({ a: 'Sie wollte zur Schule gehen.' });
    const selection = select([textOf(root, 'a', 'zur'), 1], [textOf(root, 'a', 'Schule'), 3]);

    expect(phraseFromSelection(root, selection)).toEqual({ sentenceId: 'a', start: 11, end: 21, text: 'zur Schule', kind: 'phrase' });
  });

  it('cuts a selection that runs into the next sentence at the end of the first one', () => {
    const root = render({ a: 'Er kam spät.', b: 'Sie schlief schon.' });
    const selection = select([textOf(root, 'a', 'spät'), 0], [textOf(root, 'b', 'schlief'), 3]);

    expect(phraseFromSelection(root, selection)).toMatchObject({ sentenceId: 'a', text: 'spät', kind: 'word' });
  });

  it('ignores a selection of punctuation only and a selection outside the reader', () => {
    const root = render({ a: 'Ja – nein.' });
    const dash = Array.from(root.querySelectorAll('span span')).find((s) => s.textContent === ' – ')!.firstChild!;
    expect(phraseFromSelection(root, select([dash, 0], [dash, 3]))).toBeNull();

    const outside = document.createElement('p');
    outside.textContent = 'elsewhere';
    document.body.append(outside);
    expect(phraseFromSelection(root, select([outside.firstChild!, 0], [outside.firstChild!, 4]))).toBeNull();
  });
});

describe('wordFromTarget', () => {
  it('returns the tapped token with its offsets', () => {
    const root = render({ a: 'Der Hund schläft.' });
    const token = textOf(root, 'a', 'Hund').parentElement!;

    expect(wordFromTarget(token)).toEqual({ sentenceId: 'a', start: 4, end: 8, text: 'Hund', kind: 'word' });
  });

  it('ignores taps on punctuation and spaces', () => {
    const root = render({ a: 'Der Hund.' });
    const dot = Array.from(root.querySelectorAll('span span')).find((s) => s.textContent === '.')!;

    expect(wordFromTarget(dot)).toBeNull();
  });
});
