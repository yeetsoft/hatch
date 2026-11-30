import { describe, expect, it } from 'vitest';
import { failedFigures, NO_AMBITION, reportCells, summaryText } from './reportFigures';
import type { AmbitionReport, AmbitionReportTotals } from '../types';

const NOW = new Date(2026, 10, 29, 12, 0);

const totals = (over: Partial<AmbitionReportTotals> = {}): AmbitionReportTotals => ({
  capabilities: { total: 52, holds: 21, inFlight: 8, waitsOnPerson: 2, notStarted: 21 },
  deliveredInPeriod: 11,
  openEpics: 5,
  shippedEpics: 4,
  shippedStories: 17,
  next: { key: 'HA-12', title: 'Pay by card', at: new Date(2027, 0, 30, 15, 0).toISOString() },
  spentUsd: 412.5,
  budgetUsd: 900,
  withoutBudget: 0,
  unpricedSessions: 0,
  ...over,
});

const SUMMARY = {
  client: '1 ambition is running. 21 of 52 capabilities are delivered, 11 of them in these two weeks. Pay by card is likely to finish next, by 30 January.',
  team: '1 ambition is running. 21 of 52 capabilities hold, 11 of them in these two weeks. Pay by card (HA-12) is likely to finish next, by 30 January.',
};

/* The rows are not read: every cell comes from `totals`. */
const report = (over: Partial<AmbitionReportTotals> = {}, rows = 1): AmbitionReport => ({
  to: NOW.toISOString(),
  readAt: NOW.toISOString(),
  ambitions: Array.from({ length: rows }, () => ({}) as AmbitionReport['ambitions'][number]),
  totals: totals(over),
  comingUp: [],
  summary: rows === 0 ? null : SUMMARY,
});

const cells = (r: AmbitionReport, reader: 'client' | 'team', words = 'in these two weeks') => {
  const out = reportCells(r, reader, words, NOW);
  if (out === null) throw new Error('expected cells');
  return out;
};

describe('the first cell', () => {
  it('says how many are delivered, and how many came in the period', () => {
    expect(cells(report(), 'client').delivered).toEqual({
      label: 'Capabilities delivered',
      figure: '21 of 52',
      change: '+11 in these two weeks',
    });
  });

  it('is "Capabilities that hold" for the team', () => {
    expect(cells(report(), 'team').delivered.label).toBe('Capabilities that hold');
  });

  it.each([
    ['in these four weeks', '+11 in these four weeks'],
    ['since each ambition started', '+11 since each ambition started'],
    ['from 2 to 15 January', '+11 from 2 to 15 January'],
  ] as const)('says the words it is given: %s', (period, change) => {
    expect(cells(report(), 'client', period).delivered.change).toBe(change);
  });
});

describe('the second cell', () => {
  it('counts in progress without the waiting, and says how many wait', () => {
    expect(cells(report(), 'client').inProgress).toEqual({
      label: 'In progress',
      figure: '8',
      under: 'across 5 open epics · 2 more waiting on a decision',
    });
  });

  it('uses the board’s words for the team', () => {
    const cell = cells(report(), 'team').inProgress;

    expect(cell.label).toBe('In flight');
    expect(cell.under).toBe('across 5 open epics · 2 more waiting on a person');
  });

  it('drops the second clause with nothing waiting', () => {
    const none = report({ capabilities: { total: 52, holds: 21, inFlight: 8, waitsOnPerson: 0, notStarted: 23 } });

    expect(cells(none, 'client').inProgress.under).toBe('across 5 open epics');
    expect(cells(none, 'team').inProgress.under).toBe('across 5 open epics');
  });

  it('reads one open epic in the singular', () => {
    expect(cells(report({ openEpics: 1 }), 'client').inProgress.under).toContain('across 1 open epic ·');
  });
});

describe('the third cell', () => {
  it('names the period in its label and counts epics then stories', () => {
    expect(cells(report(), 'client').shipped).toEqual({
      label: 'Shipped in these two weeks',
      figure: '4 epics',
      under: '17 stories',
    });
  });

  it('reads one in the singular, and since-start in its own words', () => {
    const one = cells(report({ shippedEpics: 1, shippedStories: 1 }), 'client', 'since each ambition started').shipped;

    expect(one).toEqual({ label: 'Shipped since each ambition started', figure: '1 epic', under: '1 story' });
  });

  it('reads none as zero', () => {
    const none = cells(report({ shippedEpics: 0, shippedStories: 0 }), 'client', 'in these four weeks').shipped;

    expect(none).toEqual({ label: 'Shipped in these four weeks', figure: '0 epics', under: '0 stories' });
  });
});

describe('the fourth cell', () => {
  it('gives the title and the date, with no key for the client', () => {
    expect(cells(report(), 'client').next).toEqual({
      label: 'Likely next to finish',
      figure: 'Pay by card',
      key: null,
      under: 'by 30 Jan 2027',
    });
  });

  it('puts the key beside the title for the team', () => {
    expect(cells(report(), 'team').next.key).toBe('HA-12');
  });

  it('leaves the year out of a date in this year', () => {
    const soon = report({ next: { key: 'HA-12', title: 'Pay by card', at: new Date(2026, 11, 8, 9, 0).toISOString() } });

    expect(cells(soon, 'client').next.under).toBe('by 8 Dec');
  });

  it('says it is too early to say, and nothing under it, with no range', () => {
    for (const reader of ['client', 'team'] as const) {
      expect(cells(report({ next: null }), reader).next).toEqual({
        label: 'Likely next to finish',
        figure: 'Too early to say',
        key: null,
        under: null,
      });
    }
  });
});

describe('the fifth cell', () => {
  it('is the team’s alone', () => {
    expect(cells(report(), 'client').spent).toBeNull();
    expect(cells(report(), 'team').spent).not.toBeNull();
  });

  it('reads spent against the budgets where every ambition has one', () => {
    expect(cells(report(), 'team').spent).toEqual({ label: 'Spent', figure: '$412.50 of $900.00', notes: [] });
  });

  it.each([
    [1, '1 ambition has no budget'],
    [2, '2 ambitions have no budget'],
  ])('reads %i without a budget as spent alone, with a line', (n, line) => {
    expect(cells(report({ withoutBudget: n }), 'team').spent).toEqual({
      label: 'Spent',
      figure: '$412.50 spent',
      notes: [line],
    });
  });

  it('says the figure is a floor where a session had no price', () => {
    const floor = cells(report({ unpricedSessions: 3 }), 'team').spent;

    expect(floor?.figure).toBe('$412.50 of $900.00');
    expect(floor?.notes).toEqual(['3 sessions carried no price, so this reads as at least that much.']);
  });

  it('keeps both lines, no budget first', () => {
    const both = cells(report({ withoutBudget: 1, unpricedSessions: 1 }), 'team').spent;

    expect(both?.notes).toEqual([
      '1 ambition has no budget',
      '1 session carried no price, so this reads as at least that much.',
    ]);
  });

  it('reads nothing spent as $0', () => {
    expect(cells(report({ spentUsd: 0, budgetUsd: 0 }), 'team').spent?.figure).toBe('$0 of $0');
  });
});

describe('with no ambition', () => {
  it('has no cells at all', () => {
    expect(reportCells(report({}, 0), 'client', '2w', NOW)).toBeNull();
    expect(reportCells(report({}, 0), 'team', '2w', NOW)).toBeNull();
  });

  it('has one sentence to say', () => {
    expect(NO_AMBITION).toBe('No ambition is under way in this scope, and none finished in this period.');
  });
});

describe('a failed read', () => {
  it('says so, then why', () => {
    expect(failedFigures('Network down.')).toBe('The figures could not be read. Network down.');
  });
});

describe('the client’s words', () => {
  it('hold no money and no key anywhere', () => {
    const words = JSON.stringify(cells(report({ withoutBudget: 1, unpricedSessions: 2 }), 'client'));

    expect(words).not.toContain('$');
    expect(words).not.toContain('HA-12');
    expect(words).not.toContain('budget');
  });
});

describe('the summary paragraph', () => {
  it('is the server’s wording for the reader, unchanged', () => {
    expect(summaryText(report(), 'client')).toBe(SUMMARY.client);
    expect(summaryText(report(), 'team')).toBe(SUMMARY.team);
  });

  it('is null where the server gave none', () => {
    expect(summaryText(report({}, 0), 'client')).toBeNull();
    expect(summaryText(report({}, 0), 'team')).toBeNull();
  });
});
