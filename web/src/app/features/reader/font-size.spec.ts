import { TestBed } from '@angular/core/testing';
import { FONT_SIZE_REM, FONT_SIZE_STORAGE_KEY, FontSizeSetting, parseFontSize } from './font-size';

describe('FontSizeSetting', () => {
  beforeEach(() => {
    localStorage.clear();
    TestBed.resetTestingModule();
  });

  it('parses only the three known steps and defaults to medium', () => {
    expect(parseFontSize('small')).toBe('small');
    expect(parseFontSize('large')).toBe('large');
    expect(parseFontSize('huge')).toBe('medium');
    expect(parseFontSize(null)).toBe('medium');
  });

  it('defaults to medium without a stored value', () => {
    expect(TestBed.inject(FontSizeSetting).current()).toBe('medium');
  });

  it('restores the stored step', () => {
    localStorage.setItem(FONT_SIZE_STORAGE_KEY, 'large');
    const setting = TestBed.inject(FontSizeSetting);
    expect(setting.current()).toBe('large');
    expect(setting.rem()).toBe(FONT_SIZE_REM.large);
  });

  it('stores a changed step', () => {
    TestBed.inject(FontSizeSetting).set('small');
    expect(localStorage.getItem(FONT_SIZE_STORAGE_KEY)).toBe('small');
  });

  it('keeps working when storage throws', () => {
    const setting = TestBed.inject(FontSizeSetting);
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new Error('blocked');
    });
    setting.set('large');
    expect(setting.current()).toBe('large');
    vi.restoreAllMocks();
  });
});
