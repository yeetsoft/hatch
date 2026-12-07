import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it } from 'vitest';
import { avatarColorFor } from '../lib/avatarColor';
import { initialOf } from '../lib/initialOf';
import { Avatar } from './Avatar';

describe('initialOf', () => {
  it('is the first letter, upper-cased', () => {
    expect(initialOf('ada lovelace')).toBe('A');
    expect(initialOf('Omar')).toBe('O');
  });

  it('skips leading spaces', () => {
    expect(initialOf('  dana')).toBe('D');
  });

  it('takes a whole character, not half of one', () => {
    expect(initialOf('😀 smile')).toBe('😀');
  });

  it('is empty for a name with nothing in it', () => {
    expect(initialOf('   ')).toBe('');
  });
});

describe('<Avatar>', () => {
  const markup = renderToStaticMarkup(<Avatar name="ada lovelace" />);

  it('shows the initial in a circle hidden from readers', () => {
    expect(markup).toMatch(/<span class="peck-avatar" aria-hidden="true"[^>]*>A<\/span>/);
  });

  it('wears the colour the name picks', () => {
    expect(markup).toContain(`background:${avatarColorFor('ada lovelace')}`);
  });

  it('still reads the full name to anybody who cannot see the circle', () => {
    expect(markup).toContain('<span class="peck-name">ada lovelace</span>');
  });

  it('shows the name beside the circle when asked', () => {
    const shown = renderToStaticMarkup(<Avatar name="ada lovelace" showName />);

    expect(shown).toContain('<span class="peck-avatar-name">ada lovelace</span>');
    expect(shown).not.toContain('peck-name');
  });

  it('draws a smaller circle when asked', () => {
    expect(renderToStaticMarkup(<Avatar name="ada lovelace" small />)).toMatch(/<span class="peck-avatar peck-avatar--small"/);
  });
});
