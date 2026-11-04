import { pickPosition } from './visible-position';

describe('pickPosition', () => {
  const s = (id: string, top: number) => ({ id, top });

  it('returns nothing when no sentence is visible', () => {
    expect(pickPosition([], 64, 800)).toBeUndefined();
  });

  it('skips a sentence whose top edge has scrolled above the top bar', () => {
    expect(pickPosition([s('a', 10), s('b', 120), s('c', 300)], 64, 800)).toBe('b');
  });

  it('accepts a sentence exactly at the top offset', () => {
    expect(pickPosition([s('a', 64), s('b', 100)], 64, 800)).toBe('a');
  });

  it('falls back to the first visible sentence when none starts inside the viewport', () => {
    expect(pickPosition([s('long', -400)], 64, 800)).toBe('long');
  });
});
