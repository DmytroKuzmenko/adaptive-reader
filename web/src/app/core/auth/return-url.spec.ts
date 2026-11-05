import { safeReturnUrl } from './return-url';

describe('safeReturnUrl', () => {
  it('keeps same-app paths including query and fragment', () => {
    expect(safeReturnUrl('/read/abc/def')).toBe('/read/abc/def');
    expect(safeReturnUrl('/library/add?x=1#top')).toBe('/library/add?x=1#top');
  });

  it('falls back for anything that could leave the app or loop back to the login page', () => {
    for (const bad of [null, undefined, '', 'library', 'https://evil.example', '//evil.example', '/\\evil.example', '/login', '/login?returnUrl=%2Flibrary']) {
      expect(safeReturnUrl(bad)).toBe('/library');
    }
  });

  it('uses the given fallback', () => {
    expect(safeReturnUrl('//x', '/settings')).toBe('/settings');
  });
});
