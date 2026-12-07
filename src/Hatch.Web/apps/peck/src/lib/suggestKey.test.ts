import { describe, expect, it } from 'vitest';
import { suggestKey } from './suggestKey';

describe('suggestKey', () => {
  it('takes the first four characters of a single word, in capitals', () => {
    expect(suggestKey('Garden')).toBe('GARD');
    expect(suggestKey('home')).toBe('HOME');
  });

  it('takes a short word whole', () => {
    expect(suggestKey('Yard')).toBe('YARD');
    expect(suggestKey('Co')).toBe('CO');
  });

  it('takes the initials of many words', () => {
    expect(suggestKey('Weekend Projects')).toBe('WP');
    expect(suggestKey('the big spring clean')).toBe('TBSC');
  });

  it('stops at six initials', () => {
    expect(suggestKey('a b c d e f g h')).toBe('ABCDEF');
  });

  it('strips accents', () => {
    expect(suggestKey('Écoles Élémentaires')).toBe('EE');
    expect(suggestKey('Çà')).toBe('CA');
  });

  it('keeps digits, but starts on a letter', () => {
    expect(suggestKey('Plan 9')).toBe('P9');
    expect(suggestKey('2nd Garden')).toBe('NDGA');
    expect(suggestKey('42')).toBe('');
  });

  it('ignores punctuation and extra spaces', () => {
    expect(suggestKey("  Mary's   to-do's!  ")).toBe('MTD');
  });

  it('is empty where nothing is left to make a key of', () => {
    expect(suggestKey('')).toBe('');
    expect(suggestKey('   ')).toBe('');
    expect(suggestKey('!!!')).toBe('');
    expect(suggestKey('日本')).toBe('');
    expect(suggestKey('A')).toBe('');
  });
});
