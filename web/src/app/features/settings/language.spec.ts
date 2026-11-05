import { choiceFor, normalizeLanguageTag } from './language';

describe('language settings', () => {
  it('accepts language tags the way the server does', () => {
    expect(normalizeLanguageTag('uk')).toBe('uk');
    expect(normalizeLanguageTag('  PT-BR ')).toBe('pt-br');
    expect(normalizeLanguageTag('zh-hans-cn')).toBe('zh-hans-cn');
  });

  it('rejects everything else', () => {
    for (const bad of ['', ' ', 'e', 'en_US', 'english', '12', 'en-', 'zh-hans-cna', 'ру']) {
      expect(normalizeLanguageTag(bad)).toBeUndefined();
    }
  });

  it('maps stored values to the select entry', () => {
    expect(choiceFor('de')).toBe('de');
    expect(choiceFor('pl')).toBe('other');
  });
});
