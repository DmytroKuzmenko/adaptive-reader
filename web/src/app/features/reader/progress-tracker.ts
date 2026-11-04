import { pickPosition } from './visible-position';

/** Height of the fixed top bar; sentences under it do not count as visible. */
export const TOP_BAR_HEIGHT = 64;

/**
 * Watches the sentences of one rendered section with an IntersectionObserver and reports the reading position
 * (the first sentence whose top edge is in the viewport) whenever it may have changed.
 */
export class ProgressTracker {
  private readonly visible = new Set<HTMLElement>();
  private readonly observer: IntersectionObserver | undefined;
  private frame: number | undefined;
  private readonly onScroll = () => this.schedule();

  constructor(
    private readonly root: HTMLElement,
    private readonly onPosition: (sentenceId: string) => void,
  ) {
    if (typeof IntersectionObserver === 'undefined') return;

    this.observer = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          const element = entry.target as HTMLElement;
          if (entry.isIntersecting) this.visible.add(element);
          else this.visible.delete(element);
        }
        this.schedule();
      },
      { rootMargin: `-${TOP_BAR_HEIGHT}px 0px 0px 0px` },
    );
    root.querySelectorAll<HTMLElement>('[data-sentence-id]').forEach((el) => this.observer?.observe(el));
    window.addEventListener('scroll', this.onScroll, { passive: true });
  }

  dispose(): void {
    this.observer?.disconnect();
    window.removeEventListener('scroll', this.onScroll);
    if (this.frame !== undefined) cancelAnimationFrame(this.frame);
    this.visible.clear();
  }

  // Which intersecting sentence is first changes with scrolling even when the intersecting set does not.
  private schedule(): void {
    if (this.frame !== undefined) return;
    this.frame = requestAnimationFrame(() => {
      this.frame = undefined;
      const ordered = [...this.visible].sort((a, b) =>
        a.compareDocumentPosition(b) & Node.DOCUMENT_POSITION_FOLLOWING ? -1 : 1,
      );
      const id = pickPosition(
        ordered.map((el) => ({ id: el.dataset['sentenceId'] ?? '', top: el.getBoundingClientRect().top })),
        TOP_BAR_HEIGHT,
        window.innerHeight,
      );
      if (id) this.onPosition(id);
    });
  }
}
