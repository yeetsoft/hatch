import { describe, expect, it } from 'vitest';
import { PLAIN_VIEW } from './steerView';
import type { SteerView } from './steerView';
import { BUILT_IN_VIEWS, matchingView, nameProblem, openingAddress, resolveOpening } from './steerViews';

const view = (over: Partial<SteerView> = {}): SteerView => ({ ...PLAIN_VIEW, ...over });
const saved = [
  { id: 'a1', name: 'Pager', query: 'search=pager' },
  { id: 'b2', name: 'My climbs', query: 'filter=climbing' },
];

describe('the built-in views', () => {
  it('are seven, each one filter', () => {
    expect(BUILT_IN_VIEWS.map((b) => [b.slug, b.name, b.view.filters])).toEqual([
      ['waiting-on-me', 'Waiting on me', ['waiting-on-person']],
      ['climbing', 'Climbing', ['climbing']],
      ['waiting-to-climb', 'Waiting to climb', ['waiting-to-climb']],
      ['at-rest', 'At rest', ['at-rest']],
      ['proposals', 'Proposals', ['has-proposal']],
      ['started-by-agents', 'Started by agents this week', ['started-by-agent']],
      ['much-used', 'Much used but at rest', ['much-used-at-rest']],
    ]);
  });
});

describe('a view\u2019s name', () => {
  it('is 1 to 60 characters once trimmed', () => {
    expect(nameProblem('  ', saved)).toMatch(/1 to 60/);
    expect(nameProblem('a'.repeat(61), saved)).toMatch(/1 to 60/);
    expect(nameProblem(` ${'a'.repeat(60)} `, saved)).toBeNull();
  });

  it('is one of a kind in any case, and a view may keep its own', () => {
    expect(nameProblem(' pager ', saved)).toBe('You already have a view with that name.');
    expect(nameProblem('PAGER', saved, 'a1')).toBeNull();
    expect(nameProblem('my climbs', saved, 'a1')).toBe('You already have a view with that name.');
  });

  it('is refused past 50 views, though one of them may still be renamed', () => {
    const fifty = Array.from({ length: 50 }, (_, i) => ({ id: String(i), name: `v${i}`, query: '' }));

    expect(nameProblem('one more', fifty)).toMatch(/at most 50/);
    expect(nameProblem('renamed', fifty, '3')).toBeNull();
  });
});

describe('the view the page opens at', () => {
  it('is what the choice names, built-in or saved', () => {
    expect(resolveOpening('built:climbing', saved)).toEqual(view({ filters: ['climbing'] }));
    expect(resolveOpening('saved:a1', saved)).toEqual(view({ search: 'pager' }));
  });

  it('is nothing where the choice names nothing', () => {
    for (const opens of [null, undefined, '', 'built:nope', 'saved:zz', 'a1']) {
      expect(resolveOpening(opens, saved), String(opens)).toBeNull();
    }
  });

  it('is written onto a bare address', () => {
    expect(openingAddress(new URLSearchParams('scope=AER'), view({ filters: ['at-rest'] }))?.toString()).toBe(
      'scope=AER&filter=at-rest',
    );
  });

  it('leaves alone an address that says something, or a view that writes nothing', () => {
    expect(openingAddress(new URLSearchParams('pages=2'), view({ filters: ['at-rest'] }))).toBeNull();
    expect(openingAddress(new URLSearchParams('scope=AER'), PLAIN_VIEW)).toBeNull();
  });
});

describe('the view the list is showing', () => {
  it('is a saved one before a built-in one', () => {
    expect(matchingView(view({ filters: ['climbing'] }), saved)).toMatchObject({ kind: 'saved', key: 'saved:b2', name: 'My climbs' });
    expect(matchingView(view({ filters: ['climbing'] }), [])).toEqual({ kind: 'built', key: 'built:climbing', name: 'Climbing' });
  });

  it('matches much used but at rest whatever counts as use', () => {
    expect(matchingView(view({ filters: ['much-used-at-rest'], used: 'visits' }), [])?.key).toBe('built:much-used');
  });

  it('is none where nothing is the same', () => {
    expect(matchingView(PLAIN_VIEW, saved)).toBeNull();
    expect(matchingView(view({ filters: ['climbing'], order: 'cost' }), saved)).toBeNull();
  });
});
