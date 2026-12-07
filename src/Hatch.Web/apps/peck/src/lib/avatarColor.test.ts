/// <reference types="node" />
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import { AVATAR_PALETTE, avatarColorFor } from './avatarColor';

const css = readFileSync(new URL('../peck.css', import.meta.url), 'utf8');

/** Every value `--accent` is given, in every block of the stylesheet - each once, since the night look repeats dark's. */
const accents = [...new Set([...css.matchAll(/--accent\s*:\s*(#[0-9a-f]{3,8})\s*;/gi)].map((match) => match[1].toLowerCase()))];

describe('avatarColorFor', () => {
  it('finds the accent in both schemes, so the next tests mean something', () => {
    expect(accents).toEqual(['#ff5a1f', '#ff6a33']);
  });

  it('never offers the accent, in either scheme', () => {
    for (const colour of AVATAR_PALETTE) {
      expect(accents).not.toContain(colour.toLowerCase());
    }
  });

  it('never picks the accent, whoever the person is', () => {
    for (const name of ['Ada', 'Omar', 'Dana', 'Priya', 'Sam', 'N', '', '日本語', 'a'.repeat(200)]) {
      expect(accents).not.toContain(avatarColorFor(name).toLowerCase());
    }
  });

  it('gives a name the same colour every time', () => {
    expect(avatarColorFor('Ada')).toBe(avatarColorFor('Ada'));
  });

  it('picks from the palette', () => {
    for (const name of ['Ada', 'Omar', 'Dana']) {
      expect(AVATAR_PALETTE).toContain(avatarColorFor(name));
    }
  });

  it('uses more than one colour across different names', () => {
    const used = new Set(['Ada', 'Omar', 'Dana', 'Priya', 'Sam', 'Lee', 'Max', 'Zoe'].map(avatarColorFor));
    expect(used.size).toBeGreaterThan(1);
  });
});
