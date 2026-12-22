import { expandToTokens } from './tokens';

export interface ReaderSelection {
  sentenceId: string;
  start: number;
  end: number;
  text: string;
  kind: 'word' | 'phrase';
}

/**
 * Turns a native selection in the reader into a phrase selection (MVP_SPEC S9): it belongs to the sentence where it
 * starts, is cut at that sentence's end, and is expanded to whole tokens. Null when nothing selectable remains.
 */
export function phraseFromSelection(root: HTMLElement, selection: Selection | null): ReaderSelection | null {
  if (!selection || selection.rangeCount === 0 || selection.isCollapsed) return null;
  const range = selection.getRangeAt(0);
  const sentence = sentenceOf(range.startContainer);
  if (!sentence || !root.contains(sentence)) return null;

  const text = sentence.textContent ?? '';
  const start = offsetIn(sentence, range.startContainer, range.startOffset);
  const end = sentence.contains(range.endContainer) ? offsetIn(sentence, range.endContainer, range.endOffset) : text.length;
  const expanded = expandToTokens(text, start, end);
  if (!expanded) return null;

  const sentenceId = sentence.dataset['sentenceId'] ?? '';
  const selected = text.slice(expanded.start, expanded.end);
  return { sentenceId, ...expanded, text: selected, kind: /\s/.test(selected) ? 'phrase' : 'word' };
}

/** A tap on a rendered word token. */
export function wordFromTarget(target: EventTarget | null): ReaderSelection | null {
  const element = target instanceof Element ? target.closest<HTMLElement>('.w[data-start]') : null;
  const sentence = element?.closest<HTMLElement>('[data-sentence-id]');
  if (!element || !sentence) return null;
  const start = Number(element.dataset['start']);
  const text = element.textContent ?? '';
  return { sentenceId: sentence.dataset['sentenceId'] ?? '', start, end: start + text.length, text, kind: 'word' };
}

function sentenceOf(node: Node): HTMLElement | null {
  const element = node instanceof Element ? node : node.parentElement;
  return element?.closest<HTMLElement>('[data-sentence-id]') ?? null;
}

/** Offset of a DOM position inside the sentence text, using the `data-start` of the segment that contains it. */
export function offsetIn(sentence: HTMLElement, node: Node, offset: number): number {
  if (node === sentence) {
    // A position between the sentence's children: the start of the child at that index, or the end of the text.
    const child = sentence.childNodes[offset] as HTMLElement | undefined;
    return child?.dataset?.['start'] !== undefined ? Number(child.dataset['start']) : (sentence.textContent ?? '').length;
  }
  const segment = (node instanceof Element ? node : node.parentElement)?.closest<HTMLElement>('[data-start]');
  if (!segment || !sentence.contains(segment)) return 0;
  const base = Number(segment.dataset['start']);
  return node.nodeType === Node.TEXT_NODE ? base + offset : base + (offset > 0 ? (segment.textContent ?? '').length : 0);
}
