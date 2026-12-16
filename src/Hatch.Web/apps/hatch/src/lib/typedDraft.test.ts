import { describe, expect, it } from 'vitest';
import { draftAfterAddress, draftIsWritten } from './typedDraft';

describe('draftAfterAddress', () => {
  it('keeps a draft with a trailing space when the address holds it trimmed', () => {
    expect(draftAfterAddress('type = epic ', 'type = epic')).toBe('type = epic ');
  });

  it('keeps a draft with a leading space', () => {
    expect(draftAfterAddress(' egg', 'egg')).toBe(' egg');
  });

  it('keeps a draft with a space at both ends', () => {
    expect(draftAfterAddress('  egg  ', 'egg')).toBe('  egg  ');
  });

  it('keeps a draft the address holds as it is', () => {
    expect(draftAfterAddress('egg', 'egg')).toBe('egg');
  });

  it('takes the address when it is another query, as Back does', () => {
    expect(draftAfterAddress('egg ', 'bacon')).toBe('bacon');
    expect(draftAfterAddress('egg', '')).toBe('');
  });

  it('keeps a draft of spaces against an empty address', () => {
    expect(draftAfterAddress('   ', '')).toBe('   ');
  });

  it('takes an address with spaces of its own when the draft differs', () => {
    expect(draftAfterAddress('egg', ' bacon ')).toBe(' bacon ');
  });

  it('leaves spaces inside the text alone', () => {
    expect(draftAfterAddress('a  b ', 'a  b')).toBe('a  b ');
    expect(draftAfterAddress('a  b ', 'a b')).toBe('a b');
  });
});

describe('draftIsWritten', () => {
  it('is true when the address holds the draft trimmed', () => {
    expect(draftIsWritten('egg ', 'egg')).toBe(true);
    expect(draftIsWritten(' egg', 'egg')).toBe(true);
    expect(draftIsWritten('egg', 'egg')).toBe(true);
  });

  it('is true for a draft of spaces against an empty address', () => {
    expect(draftIsWritten('  ', '')).toBe(true);
  });

  it('is false when the address holds something else', () => {
    expect(draftIsWritten('egg ', '')).toBe(false);
    expect(draftIsWritten('egg ', 'bacon')).toBe(false);
  });

  it('is false for an address with spaces of its own, so the page trims it once', () => {
    expect(draftIsWritten(' egg', ' egg')).toBe(false);
  });

  it('leaves spaces inside the text alone', () => {
    expect(draftIsWritten('a  b ', 'a  b')).toBe(true);
    expect(draftIsWritten('a  b', 'a b')).toBe(false);
  });
});
