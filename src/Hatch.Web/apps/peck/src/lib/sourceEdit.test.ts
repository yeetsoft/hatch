import { describe, expect, it } from 'vitest';
import { BAD_LINK, kindOf, sourceOutcome } from './sourceEdit';

const source = (kind: string, quote: string | null = null, link: string | null = null) => ({ kind, quote, link });

describe('sourceOutcome', () => {
  it('sends a changed kind whole, with the quote and the link as they stand', () => {
    expect(sourceOutcome(source('slack', 'Can you?', 'https://x.test/1'), { kind: 'email' })).toEqual({
      kind: 'save',
      source: { kind: 'email', quote: 'Can you?', link: 'https://x.test/1' },
    });
  });

  it('sends a changed quote whole, with the kind and the link as they stand', () => {
    expect(sourceOutcome(source('meeting', 'old', 'https://x.test/1'), { quote: ' new ' })).toEqual({
      kind: 'save',
      source: { kind: 'meeting', quote: 'new', link: 'https://x.test/1' },
    });
  });

  it('sends a changed link whole, with the kind and the quote as they stand', () => {
    expect(sourceOutcome(source('meeting', 'q'), { link: 'http://x.test/2' })).toEqual({
      kind: 'save',
      source: { kind: 'meeting', quote: 'q', link: 'http://x.test/2' },
    });
  });

  it('sends a quote typed with no source as `other`', () => {
    expect(sourceOutcome(null, { quote: 'Said so' })).toEqual({ kind: 'save', source: { kind: 'other', quote: 'Said so', link: '' } });
  });

  it('sends a link typed with no source as `other`', () => {
    expect(sourceOutcome(null, { link: 'https://x.test' })).toEqual({ kind: 'save', source: { kind: 'other', quote: '', link: 'https://x.test' } });
  });

  it('sends a kind alone where there is no source yet', () => {
    expect(sourceOutcome(null, { kind: 'slack' })).toEqual({ kind: 'save', source: { kind: 'slack', quote: '', link: '' } });
  });

  it('sends `{}` for none', () => {
    expect(sourceOutcome(source('slack', 'q'), null)).toEqual({ kind: 'save', source: {} });
  });

  it('writes nothing for none where there is none', () => {
    expect(sourceOutcome(null, null)).toEqual({ kind: 'keep' });
  });

  it('empties the quote and keeps the kind and the link', () => {
    expect(sourceOutcome(source('slack', 'q', 'https://x.test'), { quote: '' })).toEqual({
      kind: 'save',
      source: { kind: 'slack', quote: '', link: 'https://x.test' },
    });
  });

  it.each(['ftp://x.test', 'x.test/thread', 'javascript:alert(1)'])('refuses %s with a sentence, and writes nothing', (link) => {
    expect(sourceOutcome(source('slack'), { link })).toEqual({ kind: 'refused', sentence: BAD_LINK });
  });

  it('accepts the scheme in any case', () => {
    expect(sourceOutcome(source('slack'), { link: 'HTTPS://x.test' })).toMatchObject({ kind: 'save' });
  });

  it('writes nothing for what is already there', () => {
    expect(sourceOutcome(source('slack', 'q', 'https://x.test'), { quote: ' q ' })).toEqual({ kind: 'keep' });
  });
});

describe('kindOf', () => {
  it('is the kind, `other` for one Hatch does not know, and null for no source', () => {
    expect(kindOf(source('email'))).toBe('email');
    expect(kindOf(source(''))).toBe('other');
    expect(kindOf(source('carrier pigeon'))).toBe('other');
    expect(kindOf(null)).toBeNull();
  });
});
