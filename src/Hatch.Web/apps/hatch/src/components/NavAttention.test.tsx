import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { NavAttention } from './NavAttention';
import { barShape } from '../lib/barFold';
import { BarFoldContext } from '../lib/useBarFold';
import type { BarFoldValue } from '../lib/useBarFold';
import type { Attention } from '../types';

/* No DOM here, so this is structural - react-dom/server, the way
   AttentionPanel.test.tsx reads - and only the closed control is drawn. The
   rows are bare objects: the control reads their lengths, and the panel that
   would read their fields is never open. */
const state = vi.hoisted(() => ({ attention: null as unknown }));

vi.mock('../lib/useAttentionContext', () => ({
  useAttentionContext: () => ({ attention: state.attention, reload: () => Promise.resolve() }),
}));

const rows = (n: number) => Array.from({ length: n }, () => ({})) as never;

const attention = (over: Record<string, unknown> = {}): Attention =>
  ({
    reviews: [],
    inReviewWithoutPullRequest: 0,
    questions: [],
    conflicts: [],
    reviewsHeldBack: 0,
    ...over,
  }) as Attention;

const fold = (over: Partial<BarFoldValue> = {}): BarFoldValue => ({
  ...barShape(0),
  step: 0,
  setStep: () => {},
  usageOpen: false,
  setUsageOpen: () => {},
  attentionOpen: false,
  setAttentionOpen: () => {},
  ...over,
});

const render = (a: Attention | null, compact?: boolean, over: Partial<BarFoldValue> = {}): string => {
  state.attention = a;
  return renderToStaticMarkup(
    <MemoryRouter>
      <BarFoldContext.Provider value={fold(over)}>
        <NavAttention compact={compact} />
      </BarFoldContext.Provider>
    </MemoryRouter>,
  );
};

const dots = (html: string): string[] =>
  [...html.matchAll(/hatch-attention-dot hatch-attention-dot-(\w+)/g)].map((m) => m[1]);

describe('NavAttention, compact', () => {
  it('is the robot alone at rest: no word, no pills, no dot', () => {
    const html = render(attention(), true);
    expect(html).toContain('hatch-attention-compact');
    expect(html).toContain('hatch-robot');
    expect(html).not.toContain('hatch-attention-word');
    expect(html).not.toContain('hatch-attention-pills');
    expect(html).not.toContain('hatch-attention-pill');
    expect(html).not.toContain('Clear');
    expect(dots(html)).toEqual([]);
  });

  it('draws no pill and no total while something waits, and keeps the full sentence', () => {
    const html = render(attention({ reviews: rows(2), questions: rows(3) }), true);
    expect(html).not.toContain('hatch-attention-pill');
    expect(html).toContain('aria-label="3 questions to answer, 2 pull requests to review"');
    expect(html).toContain('title="3 questions to answer, 2 pull requests to review"');
  });

  it('draws one danger dot for a trunk build, a deadlock or an exhausted runner, even beside a review or question', () => {
    for (const over of [
      { trunkBuilds: rows(1) },
      { deadlocked: rows(1) },
      { exhaustedRunners: rows(1) },
      { trunkBuilds: rows(1), reviews: rows(1), questions: rows(1) },
      { exhaustedRunners: rows(2), reviews: rows(1) },
    ]) {
      expect(dots(render(attention(over), true))).toEqual(['danger']);
    }
  });

  it('draws one warn dot for a question, alone or with a review', () => {
    expect(dots(render(attention({ questions: rows(1) }), true))).toEqual(['warn']);
    expect(dots(render(attention({ questions: rows(1), reviews: rows(4) }), true))).toEqual(['warn']);
  });

  it('draws one neutral dot for a review alone, and for another section that lights the control', () => {
    expect(dots(render(attention({ reviews: rows(1) }), true))).toEqual(['neutral']);
    expect(dots(render(attention({ approvedHeld: rows(1) }), true))).toEqual(['neutral']);
  });

  it('lights the lamp as it does today', () => {
    expect(render(attention({ reviews: rows(1) }), true)).toContain('hatch-attention-asking');
    expect(render(attention(), true)).toContain('hatch-attention-rest');
  });
});

describe('NavAttention, not compact', () => {
  it('says Clear at rest, with no dot', () => {
    const html = render(attention());
    expect(html).toContain('hatch-attention-word');
    expect(html).toContain('Clear');
    expect(html).not.toContain('hatch-attention-compact');
    expect(dots(html)).toEqual([]);
  });

  it('draws a pill per non-empty section and no total', () => {
    const html = render(attention({ trunkBuilds: rows(1), questions: rows(2), reviews: rows(3) }));
    expect(html).toContain('hatch-attention-pill-trunk');
    expect(html).toContain('hatch-attention-pill-question');
    expect(html).toContain('hatch-attention-pill-review');
    expect(html).not.toContain('hatch-attention-pill-total');
    expect(dots(html)).toEqual([]);
  });

  it('draws the one dot for an exhausted runner only, in danger', () => {
    expect(dots(render(attention({ exhaustedRunners: rows(1), questions: rows(1) })))).toEqual(['danger']);
    expect(dots(render(attention({ trunkBuilds: rows(1) })))).toEqual([]);
  });
});

describe('NavAttention, folded into the gear', () => {
  it('draws no button, with or without something waiting', () => {
    for (const a of [attention(), attention({ questions: rows(2) })]) {
      const html = render(a, true, { robotFolded: true });
      expect(html).not.toContain('<button');
      expect(html).not.toContain('hatch-attention-control');
      expect(html).not.toContain('hatch-robot');
    }
  });

  it('keeps the container the panel is anchored to, out of the tab order but focusable by script', () => {
    const html = render(attention(), true, { robotFolded: true });
    expect(html).toContain('hatch-attention hatch-attention--folded');
    expect(html).toContain('tabindex="-1"');
  });

  it('draws the container with no tabindex, and the button, when it is not folded', () => {
    const html = render(attention(), true, { robotFolded: false });
    expect(html).toContain('hatch-attention-control');
    expect(html).not.toContain('tabindex');
    expect(html).not.toContain('hatch-attention--folded');
  });
});
