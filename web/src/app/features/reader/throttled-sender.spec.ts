import { ThrottledSender } from './throttled-sender';

describe('ThrottledSender', () => {
  let sent: string[];
  let sender: ThrottledSender<string>;

  beforeEach(() => {
    vi.useFakeTimers();
    sent = [];
    sender = new ThrottledSender<string>((v) => sent.push(v), 2000);
  });

  afterEach(() => vi.useRealTimers());

  it('sends the first value immediately', () => {
    sender.push('a');
    expect(sent).toEqual(['a']);
  });

  it('holds later values and sends only the newest when the interval ends', () => {
    sender.push('a');
    vi.advanceTimersByTime(500);
    sender.push('b');
    sender.push('c');
    expect(sent).toEqual(['a']);

    vi.advanceTimersByTime(1500);
    expect(sent).toEqual(['a', 'c']);
  });

  it('sends at most once per interval while the value keeps changing', () => {
    for (let i = 0; i < 10; i++) {
      sender.push(`v${i}`);
      vi.advanceTimersByTime(500);
    }
    vi.advanceTimersByTime(2000);
    // 5 s of changes: the first value, then one send per 2 s window.
    expect(sent.length).toBeLessThanOrEqual(4);
    expect(sent.at(-1)).toBe('v9');
  });

  it('flush sends the held value at once and cancels the timer', () => {
    sender.push('a');
    sender.push('b');
    sender.flush();
    expect(sent).toEqual(['a', 'b']);

    vi.advanceTimersByTime(5000);
    expect(sent).toEqual(['a', 'b']);
  });

  it('flush without a held value sends nothing', () => {
    sender.push('a');
    sender.flush();
    expect(sent).toEqual(['a']);
  });

  it('does not send the same value twice', () => {
    sender.push('a');
    vi.advanceTimersByTime(3000);
    sender.push('a');
    sender.flush();
    expect(sent).toEqual(['a']);
  });

  it('drops a held value when the reader returns to what was already sent', () => {
    sender.push('a');
    sender.push('b');
    sender.push('a');
    vi.advanceTimersByTime(3000);
    expect(sent).toEqual(['a']);
  });

  it('immediate ignores the interval and replaces a held value', () => {
    sender.push('a');
    sender.push('b');
    sender.immediate('c');
    expect(sent).toEqual(['a', 'c']);
    vi.advanceTimersByTime(3000);
    expect(sent).toEqual(['a', 'c']);
  });
});
