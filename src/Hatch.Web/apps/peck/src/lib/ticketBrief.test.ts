import { describe, expect, it } from 'vitest';
import type { MonthTicket } from '../keep/monthTickets';
import { briefFileName, briefMarkdown, briefText } from './ticketBrief';

const ticket = (key: string, title: string, days: string[], column = 'In Progress'): MonthTicket => ({ key, title, type: 'Task', column, landed: false, days });
const tickets = [ticket('HA-12', 'A title', ['2026-11-03', '2026-11-05']), ticket('HA-3', 'Another', ['2026-11-30'], 'Done')];

describe('briefText', () => {
  it('heads the brief with the month and its year, then a line for each ticket in the order given', () => {
    expect(briefText({ month: '2026-11', tickets, hidden: 0 })).toBe(
      ['Tickets named in November 2026', '', '- HA-12 · A title · In Progress · 3 Nov, 5 Nov', '- HA-3 · Another · Done · 30 Nov'].join('\n'),
    );
  });

  it('says the year of a month that is this year too', () => {
    expect(briefText({ month: '2026-01', tickets: [], hidden: 0 })).toBe('Tickets named in January 2026');
  });

  it('folds a title with a line break and runs of spaces to one line', () => {
    const text = briefText({ month: '2026-11', tickets: [ticket('HA-1', '  Fix\nthe   door\r\n', ['2026-11-01'])], hidden: 0 });

    expect(text.split('\n')[2]).toBe('- HA-1 · Fix the door · In Progress · 1 Nov');
  });

  it('leaves the marks of markdown in a title as they were', () => {
    expect(briefText({ month: '2026-11', tickets: [ticket('HA-1', 'A *bold* [one]', ['2026-11-01'])], hidden: 0 })).toContain('A *bold* [one]');
  });

  it('ends with the hidden sentence after a blank line, for one and for more', () => {
    expect(briefText({ month: '2026-11', tickets: [tickets[0]], hidden: 2 }).endsWith('\n\nand 2 more outside your scope')).toBe(true);
    expect(briefText({ month: '2026-11', tickets: [tickets[0]], hidden: 1 }).endsWith('\n\nand 1 more')).toBe(true);
    expect(briefText({ month: '2026-11', tickets: [tickets[0]], hidden: 0 })).not.toContain('more');
  });

  it('has no hours in it', () => {
    expect(briefText({ month: '2026-11', tickets, hidden: 1 })).not.toMatch(/\bh\b|hours/i);
  });
});

describe('briefMarkdown', () => {
  it('heads the brief and links each key to the ticket at the origin', () => {
    expect(briefMarkdown({ month: '2026-11', tickets, hidden: 0, origin: 'https://hatch.example' })).toBe(
      ['# Tickets named in November 2026', '', '- [HA-12](https://hatch.example/issues/HA-12) A title · In Progress · 3 Nov, 5 Nov', '- [HA-3](https://hatch.example/issues/HA-3) Another · Done · 30 Nov', ''].join('\n'),
    );
  });

  it('takes an origin with a trailing slash as one without', () => {
    expect(briefMarkdown({ month: '2026-11', tickets: [tickets[0]], hidden: 0, origin: 'https://hatch.example/' })).toContain('(https://hatch.example/issues/HA-12)');
  });

  it('escapes the marks of markdown in a title, and folds its line breaks', () => {
    const markdown = briefMarkdown({ month: '2026-11', tickets: [ticket('HA-1', 'a\\b `c` *d* _e_ [f] <g>\nh', ['2026-11-01'])], hidden: 0, origin: 'https://x.test' });

    expect(markdown).toContain(') a\\\\b \\`c\\` \\*d\\* \\_e\\_ \\[f\\] \\<g\\> h · In Progress');
  });

  it('ends with the hidden sentence in italics', () => {
    expect(briefMarkdown({ month: '2026-11', tickets: [tickets[0]], hidden: 2, origin: 'https://x.test' }).trimEnd().endsWith('\n\n*and 2 more outside your scope*')).toBe(true);
    expect(briefMarkdown({ month: '2026-11', tickets: [tickets[0]], hidden: 1, origin: 'https://x.test' }).trimEnd().endsWith('\n\n*and 1 more*')).toBe(true);
  });
});

describe('briefFileName', () => {
  it('names the file for the month', () => {
    expect(briefFileName('2026-11')).toBe('tickets-2026-11.md');
  });
});
