/* The title levels, as data: shared by the control that draws them and the
   history's words, so neither copies the other's table. The sentences say what
   a session may do at each level, the same ones the prompt tells it. */

import type { TitleLevel } from '../types';

export type { TitleLevel };

export interface TitleLevelStep {
  name: TitleLevel;
  /** What the pill and the step say. Colour never carries the level alone. */
  word: string;
  /** The light: rewrite is green, tidy yellow, locked red. */
  class: string;
  /** A shape that differs per level, so the lights tell apart without colour. */
  glyph: string;
  /** What a session may do to the title at this level. */
  allows: string;
}

/** Every level the picker offers, in the order the band draws them - the one
    place that names a level. */
export const TITLE_LEVELS: TitleLevelStep[] = [
  {
    name: 'rewrite',
    word: 'Rewrite',
    class: 'rewrite',
    glyph: '●',
    allows: 'A session may give it a new title.',
  },
  {
    name: 'tidy',
    word: 'Tidy',
    class: 'tidy',
    glyph: '◐',
    allows: 'A session may fix its spelling, grammar and length, and it stays recognisably as written.',
  },
  {
    name: 'locked',
    word: 'Locked',
    class: 'locked',
    glyph: '■',
    allows: 'A session may not change it.',
  },
];

/** The line the band adds where the board made the title up itself. */
export const STAND_IN_WORDS = 'The board made this title up, so a session may still replace it.';

/** The level a name stands for. A board that sent none, or a name this table
    does not know, reads tidy - the default every issue carries. */
export function titleLevelStep(name: TitleLevel | string | null | undefined): TitleLevelStep {
  return TITLE_LEVELS.find((level) => level.name === name) ?? TITLE_LEVELS.find((level) => level.name === 'tidy')!;
}

/** The history's words for a level, or the name itself for one this table does not know. */
export function titleLevelWord(name: unknown): string {
  const level = TITLE_LEVELS.find((step) => step.name === name);
  return level ? level.word : String(name ?? 'none');
}
