import { describe, expect, it } from 'vitest';
import type { ListReport } from '../keep/report';
import { clientReport } from './clientReport';
import { clientText } from './clientText';
import type { Period } from './reportPeriod';
import { emptyReport, sampleReport } from './reportSamples';

const now = new Date(2026, 11, 7, 12);
const lastWeek: Period = { kind: 'week', first: '2026-11-30' };
const title = 'Week of 30 Nov';

const textOf = (report: ListReport, hours = false) =>
  clientText({ listName: 'Church office', title, answer: clientReport({ report, period: lastWeek, now, ownerName: 'Mary', hours }) });

type Out = ListReport['wentOut'][number];
const done = (key: string, asked: string | null, name = `Title of ${key}`): Out => ({
  key,
  title: name,
  askedBy: asked === null ? null : { name: asked, personId: null },
  state: 'done',
  at: '2026-12-01T09:00:00+00:00',
});
const reportWith = (changes: Partial<ListReport>): ListReport => ({ ...emptyReport(), ...changes });

describe('the client’s version as text', () => {
  it('is the whole text, without hours', () => {
    expect(textOf(sampleReport())).toBe(
      [
        'Church office · Week of 30 Nov',
        'In the week of 30 Nov, 2 things were done.',
        '4 new asks were taken in, 2 went to engineering and 1 of those has shipped.',
        '',
        'Delivered',
        'For Theo · 1',
        '- Print the notice',
        '',
        'Also done',
        '- Paint the door',
        '',
        'Shipped by engineering',
        '- HA-1 A first ticket',
        'and 1 more',
      ].join('\n'),
    );
  });

  it('holds the hours only with them on', () => {
    const text = textOf(sampleReport(), true);
    expect(text).toContain('4 new asks were taken in, 2 went to engineering, 1 of those has shipped and 1 h 30 min went into the work.');
    expect(textOf(sampleReport(), false)).not.toContain('1 h 30 min');
  });

  it('has no trailing newline, no markdown and no HTML', () => {
    const text = textOf(sampleReport(), true);
    expect(text.endsWith('\n')).toBe(false);
    expect(text).not.toMatch(/[*_`#<>[\]]/);
  });

  it('never holds a todo left out: the read for the client carries none', () => {
    const text = textOf(sampleReport());
    expect(text).not.toContain('Price the paint');
    expect(text).not.toContain('PECK-3');
  });

  it('gives seven todos seven lines, and never "more" in their stead', () => {
    const todos = Array.from({ length: 7 }, (_, i) => done(`A-${i + 1}`, 'Theo'));
    const text = textOf(reportWith({ wentOut: todos }));
    expect(text.split('\n').filter((line) => line.startsWith('- '))).toHaveLength(7);
    expect(text).toContain('For Theo · 7');
    expect(text).not.toMatch(/more/);
  });

  it('puts "Also done" last of the delivered groups, however large', () => {
    const todos = [done('A-1', 'Theo'), done('A-2', null), done('A-3', 'Mary'), done('A-4', null)];
    const text = textOf(reportWith({ wentOut: todos }));
    expect(text.indexOf('For Theo · 1')).toBeLessThan(text.indexOf('Also done'));
    expect(text).toContain('Also done\n- Title of A-2\n- Title of A-3\n- Title of A-4');
  });

  it('names shipped tickets by key and title, and says "and N more" for the ones the reader may not see', () => {
    const text = textOf(reportWith({ shipped: [{ key: 'HA-1', title: 'First' }, { key: 'HA-2', title: 'Second' }, { key: '', title: '' }, { key: '', title: '' }] }));
    expect(text.endsWith('Shipped by engineering\n- HA-1 First\n- HA-2 Second\nand 2 more')).toBe(true);
  });

  it('is the one line where no shipped ticket can be named', () => {
    const text = textOf(reportWith({ shipped: [{ key: '', title: '' }, { key: '', title: '' }, { key: '', title: '' }] }));
    expect(text.endsWith('Shipped by engineering\n3 tickets shipped.')).toBe(true);
  });

  it('has no shipped block where nothing shipped, and no delivered block where nothing was done', () => {
    const text = textOf(emptyReport());
    expect(text).toBe('Church office · Week of 30 Nov\nNothing was delivered in the week of 30 Nov.');
    expect(text).not.toContain('Delivered');
    expect(text).not.toContain('Shipped');
  });

  it('keeps a todo to one line, folding a line break in its title to a space', () => {
    const text = textOf(reportWith({ wentOut: [done('A-1', 'Theo', 'Print the\nnotice,\r\n  twice')] }));
    expect(text.split('\n')).toContain('- Print the notice, twice');
  });
});
