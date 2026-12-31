/* The categories, as data: shared by the pill that draws them, the dialog, the
   bulk form and the history's words, so none of them copies another's table. */

import type { Category } from '../types';

export type { Category };

export interface CategoryStep {
  name: Category;
  /** What the pill and the step say. Colour never carries the category alone. */
  word: string;
  /** The light: feature is green, bug red, none grey. */
  class: string;
  /** A shape that differs per category, so the pills tell apart without colour. */
  glyph: string;
  /** What the category says about the ticket. */
  says: string;
}

/** Every category the picker offers, in the order the band draws them - the
    one place that names a category. */
export const CATEGORIES: CategoryStep[] = [
  {
    name: 'feature',
    word: 'Feature',
    class: 'feature',
    glyph: '✦',
    says: 'New behaviour somebody asked for.',
  },
  {
    name: 'bug',
    word: 'Bug',
    class: 'bug',
    glyph: '✖',
    says: 'Something that works wrongly and should be put right.',
  },
  {
    name: 'none',
    word: 'None',
    class: 'none',
    glyph: '○',
    says: 'Neither: no category is said.',
  },
];

/** The category a name stands for. A board that sent none, or a name this
    table does not know, reads none - what a ticket is born with. */
export function categoryStep(name: Category | string | null | undefined): CategoryStep {
  return CATEGORIES.find((category) => category.name === name) ?? CATEGORIES.find((category) => category.name === 'none')!;
}

/** The history's words for a category, or the name itself for one this table does not know. */
export function categoryWord(name: unknown): string {
  const category = CATEGORIES.find((step) => step.name === name);
  return category ? category.word : String(name ?? 'none');
}

/** The category a ticket is filed with, by the server's own rule
    (`Categories.AtFiling`): the one named, else Bug for the bug type, else the
    parent's, else None. */
export function categoryAtFiling(named: Category | null | undefined, type: string, parents: Category | null | undefined): Category {
  return named ?? (type === 'bug' ? 'bug' : parents ?? 'none');
}
