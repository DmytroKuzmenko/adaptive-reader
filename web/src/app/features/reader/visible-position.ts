export interface VisibleSentence {
  id: string;
  /** Distance of the sentence's top edge from the top of the viewport, in pixels. */
  top: number;
}

/**
 * The reading position (MVP_SPEC S8): the first sentence whose top edge is inside the viewport below the fixed top
 * bar. When none qualifies (one long sentence fills the screen) the first visible sentence is used.
 *
 * @param visible sentences that intersect the viewport, in document order
 */
export function pickPosition(visible: readonly VisibleSentence[], topOffset: number, viewportHeight: number): string | undefined {
  const topInside = visible.find((s) => s.top >= topOffset && s.top < viewportHeight);
  return (topInside ?? visible[0])?.id;
}
