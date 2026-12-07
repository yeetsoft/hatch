import { describe, expect, it } from 'vitest';
import type { ListReport } from '../keep/report';
import { ALSO_DONE, clientReport, periodPhrase, plural } from './clientReport';
import type { Period } from './reportPeriod';
import { emptyReport, sampleReport } from './reportSamples';

const now = new Date(2026, 11, 7, 12);
const lastWeek: Period = { kind: 'week', first: '2026-11-30' };

type Out = ListReport['wentOut'][number];
const out = (key: string, asked: string | null, state: Out['state'] = 'done', at = '2026-12-01T09:00:00+00:00'): Out => ({
  key,
  title: `Title of ${key}`,
  askedBy: asked === null ? null : { name: asked, personId: null },
  state,
  at,
});

/** A report with only what the case needs: the rest of the empty one is silent. */
const reportWith = (changes: Partial<ListReport>): ListReport => ({ ...emptyReport(), ...changes });

const read = (report: ListReport, over: { period?: Period; hours?: boolean; ownerName?: string } = {}) =>
  clientReport({ report, period: over.period ?? lastWeek, now, ownerName: over.ownerName ?? 'Mary', hours: over.hours ?? false });

describe('plural', () => {
  it('says "1 thing", "2 things" and "0 things"', () => {
    expect(plural(1, 'thing', 'things')).toBe('1 thing');
    expect(plural(2, 'thing', 'things')).toBe('2 things');
    expect(plural(0, 'thing', 'things')).toBe('0 things');
  });
});

describe('the period in words', () => {
  const at = (period: Period) => periodPhrase(period, now);

  it('says this week for the week still running, and the week of its first day otherwise', () => {
    expect(at({ kind: 'week', first: '2026-12-07' })).toBe('this week');
    expect(at(lastWeek)).toBe('in the week of 30 Nov');
  });

  it('says a month, a range and one day', () => {
    expect(at({ kind: 'month', first: '2026-11-01' })).toBe('in November');
    expect(at({ kind: 'month', first: '2025-11-01' })).toBe('in November 2025');
    expect(at({ kind: 'range', first: '2026-11-03', last: '2026-11-14' })).toBe('from 3 to 14 Nov');
    expect(at({ kind: 'range', first: '2026-11-30', last: '2026-11-30' })).toBe('on 30 Nov');
  });
});

describe('the sentences', () => {
  it('open with how many things were done, capitalised at the start', () => {
    const report = reportWith({ wentOut: [out('A-1', 'Theo'), out('A-2', 'Theo')] });
    expect(read(report).sentences).toEqual(['In the week of 30 Nov, 2 things were done.']);
    expect(read(report, { period: { kind: 'week', first: '2026-12-07' } }).sentences[0]).toBe('This week, 2 things were done.');
    expect(read(report, { period: { kind: 'month', first: '2026-11-01' } }).sentences[0]).toBe('In November, 2 things were done.');
    expect(read(report, { period: { kind: 'range', first: '2026-11-03', last: '2026-11-14' } }).sentences[0]).toBe('From 3 to 14 Nov, 2 things were done.');
    expect(read(report, { period: { kind: 'range', first: '2026-11-30', last: '2026-11-30' } }).sentences[0]).toBe('On 30 Nov, 2 things were done.');
  });

  it('says "1 thing was done", never "1 things"', () => {
    expect(read(reportWith({ wentOut: [out('A-1', 'Theo')] })).sentences[0]).toBe('In the week of 30 Nov, 1 thing was done.');
  });

  it('says nothing was delivered where nothing was done, a dropped todo not counting', () => {
    expect(read(emptyReport()).sentences).toEqual(['Nothing was delivered in the week of 30 Nov.']);
    expect(read(emptyReport(), { period: { kind: 'week', first: '2026-12-07' } }).sentences).toEqual(['Nothing was delivered this week.']);
    expect(read(reportWith({ wentOut: [out('A-1', 'Theo', 'dropped')] })).sentences).toEqual(['Nothing was delivered in the week of 30 Nov.']);
  });

  it('adds a second sentence of the parts that have something, each left out at zero', () => {
    const sent = [
      { key: 'HA-1', title: 'One', landed: true },
      { key: 'HA-2', title: 'Two', landed: false },
      { key: '', title: '', landed: true },
    ];
    const totals = { ...emptyReport().totals, cameIn: 4 };
    const all = read(reportWith({ totals, sent, wentOut: [out('A-1', 'Theo')] }));
    expect(all.sentences[1]).toBe('4 new asks were taken in, 3 went to engineering and 2 of those have shipped.');

    expect(read(reportWith({ totals: { ...totals, cameIn: 1 } })).sentences[1]).toBe('1 new ask was taken in.');
    expect(read(reportWith({ sent: [sent[1]] })).sentences[1]).toBe('1 went to engineering.');
    expect(read(reportWith({ sent: [sent[0]] })).sentences[1]).toBe('1 went to engineering and 1 of those has shipped.');
    expect(read(reportWith({ totals, sent: [sent[1]] })).sentences[1]).toBe('4 new asks were taken in and 1 went to engineering.');
  });

  it('has no second sentence where no part is left', () => {
    expect(read(emptyReport()).sentences).toHaveLength(1);
    expect(read(reportWith({ wentOut: [out('A-1', 'Theo')] })).sentences).toHaveLength(1);
  });

  it('says the hours only with them on and some kept', () => {
    const time = { countedSeconds: 7800, people: [], todos: [] };
    const base = reportWith({ time, wentOut: [out('A-1', 'Theo')] });

    expect(read(base).sentences).toHaveLength(1);
    expect(read(base, { hours: true }).sentences[1]).toBe('2 h 10 min went into the work.');
    const withAsk = reportWith({ time, totals: { ...emptyReport().totals, cameIn: 2 } });
    expect(read(withAsk, { hours: true }).sentences[1]).toBe('2 new asks were taken in and 2 h 10 min went into the work.');
    expect(read(reportWith({ wentOut: [out('A-1', 'Theo')] }), { hours: true }).sentences).toHaveLength(1);
  });
});

describe('what was delivered', () => {
  it('groups by who asked, the largest group first, ties by name', () => {
    const report = reportWith({
      wentOut: [out('A-1', 'Zed'), out('A-2', 'Amy'), out('A-3', 'Theo'), out('A-4', 'Theo'), out('A-5', 'Theo'), out('A-6', 'Zed')],
    });
    const groups = read(report).delivered;

    expect(groups.map((group) => group.heading)).toEqual(['For Theo · 3', 'For Zed · 2', 'For Amy · 1']);
    expect(groups[0].todos).toEqual([
      { key: 'A-3', title: 'Title of A-3' },
      { key: 'A-4', title: 'Title of A-4' },
      { key: 'A-5', title: 'Title of A-5' },
    ]);
  });

  it('keeps the todo’s own title, oldest first', () => {
    const report = reportWith({
      wentOut: [out('A-2', 'Theo', 'done', '2026-12-02T09:00:00+00:00'), out('A-1', 'Theo', 'done', '2026-12-01T09:00:00+00:00')],
    });
    expect(read(report).delivered[0].todos.map((todo) => todo.key)).toEqual(['A-1', 'A-2']);
  });

  it('puts todos asked by nobody or by the reader last under "Also done", even where that is the largest', () => {
    const report = reportWith({ wentOut: [out('A-1', null), out('A-2', 'Mary'), out('A-3', 'Mary'), out('A-4', 'Theo')] });
    const groups = read(report).delivered;

    expect(groups.map((group) => group.heading)).toEqual(['For Theo · 1', ALSO_DONE]);
    expect(groups[1].todos.map((todo) => todo.key)).toEqual(['A-1', 'A-2', 'A-3']);
    expect(groups[1].name).toBeNull();
    expect(JSON.stringify(groups)).not.toContain('For Mary');
    expect(JSON.stringify(groups)).not.toContain('You');
  });

  it('does not list a dropped todo', () => {
    const report = reportWith({ wentOut: [out('A-1', 'Theo'), out('A-2', 'Theo', 'dropped'), out('A-3', 'Amy', 'dropped')] });
    const groups = read(report).delivered;

    expect(groups.map((group) => group.heading)).toEqual(['For Theo · 1']);
    expect(JSON.stringify(groups)).not.toContain('A-2');
  });

  it('has no group where nothing was done', () => {
    expect(read(emptyReport()).delivered).toEqual([]);
  });
});

describe('what engineering shipped', () => {
  it('names the tickets the reader may see and counts the rest as more', () => {
    expect(read(sampleReport()).shipped).toEqual({ named: [{ key: 'HA-1', title: 'A first ticket' }], more: 1, line: null });
  });

  it('is one line where none is named', () => {
    const hidden = { key: '', title: '' };
    expect(read(reportWith({ shipped: [hidden, hidden, hidden] })).shipped).toEqual({ named: [], more: 3, line: '3 tickets shipped.' });
    expect(read(reportWith({ shipped: [hidden] })).shipped?.line).toBe('1 ticket shipped.');
  });

  it('is no section where none shipped', () => {
    expect(read(emptyReport()).shipped).toBeNull();
  });
});

describe('the hours', () => {
  const time = { countedSeconds: 3600, people: [], todos: [] };

  it('are offered where the read holds time, and held only with the tick on', () => {
    expect(read(reportWith({ time })).offered).toBe(true);
    expect(read(reportWith({ time })).hours).toBeNull();
    expect(read(reportWith({ time }), { hours: true }).hours).toBe(3600);
  });

  it('are not offered where none was kept, time on left-out todos alone not offering them', () => {
    const none = reportWith({ leftOut: { todos: 2, countedSeconds: 900 } });
    expect(read(none).offered).toBe(false);
    expect(read(none, { hours: true }).hours).toBeNull();
  });
});
