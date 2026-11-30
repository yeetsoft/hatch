import { describe, expect, it } from 'vitest';
import { boardReadLine, paperDefinitions, reportDefinitions } from './reportDefinitions';

/* Dates are built from local parts, so the test does not depend on the time
   zone of the machine it runs on. */
const NOW = new Date(2026, 0, 20, 12, 0);
const iso = (...parts: [number, number, number, number, number]) => new Date(...parts).toISOString();

describe('the definitions on paper', () => {
  it.each([
    ['client', ['Delivered', 'Likely done']],
    ['team', ['Holds', 'Likely done']],
  ] as const)('are the first two for the %s, under the same terms', (reader, terms) => {
    expect(paperDefinitions(reader).map((d) => d.term)).toEqual(terms);
    expect(paperDefinitions(reader).map((d) => d.term)).toEqual(reportDefinitions(reader).slice(0, 2).map((d) => d.term));
  });

  it.each(['client', 'team'] as const)('are short enough for the first page, for the %s', (reader) => {
    for (const { text } of paperDefinitions(reader)) {
      expect(text.length).toBeLessThanOrEqual(130);
    }
  });

  it('name no column, no key and no verdict word for the client', () => {
    const all = paperDefinitions('client').map((d) => `${d.term} ${d.text}`).join(' ');

    expect(all).not.toMatch(/holds?|verdict|column|[A-Z]{2,}-d+/i);
  });

  it('name the newest verdict for the team', () => {
    expect(paperDefinitions('team')[0]!.text).toContain('newest verdict');
  });
});

describe('the definitions for the client', () => {
  const definitions = reportDefinitions('client');

  it('are three, in order', () => {
    expect(definitions.map((d) => d.term)).toEqual(['Delivered', 'Likely done', 'Sooner or later']);
  });

  it('say what the ticket says', () => {
    expect(definitions.map((d) => d.text)).toEqual([
      'A capability is delivered when the finished work has been checked and does what the capability says.',
      'A range of dates worked out from the pace so far: how fast capabilities have been delivered since the start, and over the last three weeks. It is a forecast, not a promise, and it appears once three capabilities are delivered.',
      'How far the middle of that range moved since the start of the period. A move of three days or less reads as steady.',
    ]);
  });

  it('name no column, no key and no verdict word', () => {
    const all = definitions.map((d) => `${d.term} ${d.text}`).join(' ');

    expect(all).not.toMatch(/\bholds?\b|verdict|column|[A-Z]{2,}-\d+/i);
  });
});

describe('the definitions for the team', () => {
  const definitions = reportDefinitions('team');

  it('are three, with Holds in place of Delivered', () => {
    expect(definitions.map((d) => d.term)).toEqual(['Holds', 'Likely done', 'Sooner or later']);
  });

  it('name the newest verdict', () => {
    expect(definitions[0].text).toContain('newest verdict is "holds"');
    expect(definitions[0].text).toContain('"does not hold" or "cannot tell"');
  });

  it('say the same two things in the board\'s words', () => {
    expect(definitions[1].text).toBe(
      'A range of dates worked out from the pace so far: how fast capabilities have come to hold since the start, and over the last three weeks. It is a forecast, not a promise, and it appears once three capabilities hold.',
    );
    expect(definitions[2].text).toBe(reportDefinitions('client')[2].text);
  });
});

describe('the numbers', () => {
  it.each(['client', 'team'] as const)('are the docs\' three, and no other, for the %s', (reader) => {
    const all = reportDefinitions(reader)
      .map((d) => d.text)
      .join(' ');

    /* three delivered, three weeks, three days: "three", never a digit. */
    expect(all).not.toMatch(/\d/);
    expect(all.match(/\bthree\b/g)).toHaveLength(3);
  });
});

describe('the line saying when the board was read', () => {
  it('says the day and the time, zero padded', () => {
    expect(boardReadLine(iso(2026, 0, 15, 9, 2), NOW)).toBe('Board read on 15 January at 09:02.');
  });

  it('reads a time of day on a 24-hour clock', () => {
    expect(boardReadLine(iso(2026, 2, 3, 17, 45), NOW)).toBe('Board read on 3 March at 17:45.');
    expect(boardReadLine(iso(2026, 2, 3, 0, 0), NOW)).toBe('Board read on 3 March at 00:00.');
  });

  it('adds the year only where it is not the year of now', () => {
    expect(boardReadLine(iso(2027, 0, 3, 9, 2), NOW)).toBe('Board read on 3 January 2027 at 09:02.');
    expect(boardReadLine(iso(2025, 11, 31, 23, 59), NOW)).toBe('Board read on 31 December 2025 at 23:59.');
  });

  it('draws no line for a value that is not a moment', () => {
    expect(boardReadLine('', NOW)).toBeNull();
    expect(boardReadLine('yesterday-ish', NOW)).toBeNull();
  });
});
