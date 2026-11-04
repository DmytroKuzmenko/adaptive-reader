/**
 * Sends values at most once per interval: the first value goes out immediately, later ones are held and the newest
 * is sent when the interval ends. `flush()` sends the held value now (page hidden, section left), and `immediate()`
 * sends regardless of the interval (a section was just opened). Consecutive equal values are not sent twice.
 */
export class ThrottledSender<T> {
  private lastSent: { value: T } | undefined;
  private lastSentAt = Number.NEGATIVE_INFINITY;
  private pending: { value: T } | undefined;
  private timer: ReturnType<typeof setTimeout> | undefined;

  constructor(
    private readonly send: (value: T) => void,
    private readonly intervalMs = 2000,
    private readonly equals: (a: T, b: T) => boolean = (a, b) => a === b,
  ) {}

  push(value: T): void {
    if (this.lastSent && this.equals(this.lastSent.value, value)) {
      // Back at what the server already has: drop anything held.
      this.cancelPending();
      return;
    }

    const wait = this.lastSentAt + this.intervalMs - Date.now();
    if (wait <= 0) {
      this.cancelPending();
      this.emit(value);
      return;
    }

    this.pending = { value };
    this.timer ??= setTimeout(() => {
      this.timer = undefined;
      this.flush();
    }, wait);
  }

  immediate(value: T): void {
    this.cancelPending();
    this.emit(value);
  }

  flush(): void {
    const held = this.pending;
    this.cancelPending();
    if (held) this.emit(held.value);
  }

  private cancelPending(): void {
    this.pending = undefined;
    if (this.timer !== undefined) {
      clearTimeout(this.timer);
      this.timer = undefined;
    }
  }

  private emit(value: T): void {
    if (this.lastSent && this.equals(this.lastSent.value, value)) return;
    this.lastSent = { value };
    this.lastSentAt = Date.now();
    this.send(value);
  }
}
