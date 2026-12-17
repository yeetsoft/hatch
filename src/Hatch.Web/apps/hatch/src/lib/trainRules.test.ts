import { describe, expect, it } from 'vitest';
import { DOC_PAGES, docPage, renderDocs } from './docs';
import { MOVER_KEY, TRAIN_RULES } from './trainRules';

/* The board's own numbers when nothing has set them: the interval a loop looks at the trains, the bound a
   runner may go unheard from, and how long a ready head is watched. */
const DEFAULTS = { bounds: { runnerGoneSeconds: 90, watchSeconds: 600 }, interval: 'every 5 seconds' };

const page = docPage(DOC_PAGES, 'review-pull-requests-and-the-merge-train');

describe('the six rules', () => {
  it('are six, numbered in order, and each is two sentences', () => {
    expect(TRAIN_RULES.map((r) => r.n)).toEqual([1, 2, 3, 4, 5, 6]);
    for (const rule of TRAIN_RULES) {
      const sentences = rule.text(DEFAULTS).split(/\.\s+(?=[A-Z])/);
      expect(sentences, `rule ${rule.n}`).toHaveLength(2);
    }
  });

  it('type no number: they come from what they are given', () => {
    const other = { bounds: { runnerGoneSeconds: 31, watchSeconds: 7200 }, interval: 'every 12 seconds' };
    const text = TRAIN_RULES.map((r) => r.text(other)).join(' ');
    expect(text).toContain('31 seconds');
    expect(text).toContain('stays ready for 120 minutes');
    expect(text).toContain('Every 12 seconds the driver');
    expect(text).not.toMatch(/\b(5|90|600|10)\b/);
  });

  it('name the seven who move a ticket, nobody last', () => {
    expect(MOVER_KEY.map((k) => k.kind)).toEqual(['driver', 'forge', 'runner', 'turn', 'ticket', 'person', 'nobody']);
  });
});

describe('the docs page on review, pull requests and the merge train', () => {
  it('exists, with a heading the dialog links to', () => {
    expect(page).toBeDefined();
    expect(renderDocs(page!.body).ids).toContain('the-merge-train');
  });

  it.each(TRAIN_RULES.map((r) => [r.n, r] as const))("says rule %i in the dialog's own words, at the default numbers", (_, rule) => {
    const body = page!.body;
    expect(body).toContain(rule.title);
    expect(body).toContain(rule.text(DEFAULTS));
  });
});
