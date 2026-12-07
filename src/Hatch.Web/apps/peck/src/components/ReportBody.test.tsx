import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import { emptyReport, sampleReport } from '../lib/reportSamples';
import type { Period } from '../lib/reportPeriod';
import { ReportBody, type ReportBodyProps } from './ReportBody';
import { PeriodControl, ReportWaiting } from './ReportScreen';

const now = new Date(2026, 11, 7, 12);
const period: Period = { kind: 'week', first: '2026-11-30' };

const draw = (overrides: Partial<ReportBodyProps> = {}) =>
  renderToStaticMarkup(<ReportBody report={sampleReport()} before={null} period={period} listKey="PECK" ownerName="Mary" now={now} {...overrides} />);

/** The markup's words, as a reader meets them. */
const words = (markup: string) => markup.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ');

describe('ReportBody', () => {
  it('draws the table with a row a day and a totals row', () => {
    const text = words(draw());
    expect(text).toContain('Day Came in Done Dropped Mon 30 Nov 3 0 0 Tue 1 Dec 1 2 1 Total 4 2 1');
  });

  it('links a shipped ticket to the board in a new tab, and counts one it may not name', () => {
    const markup = draw();
    expect(markup).toContain('href="/issues/HA-1" target="_blank" rel="noopener noreferrer"');
    expect(words(markup)).toContain('2 shipped');
    expect(words(markup)).toContain('1 shipped outside your scope.');
    expect(markup.match(/href="\/issues\//g)).toHaveLength(1);
  });

  it('links each of the oldest open to its todo, aged at the period’s end', () => {
    const markup = draw();
    expect(markup).toContain('href="/peck/lists/PECK/todos/PECK-1"');
    expect(words(markup)).toContain('Book the hall You · 5d');
    expect(words(markup)).toContain('Mend the gate 2d');
  });

  it('says how often an open todo was asked for, only where it was more than once', () => {
    const text = words(draw());
    expect(text).toContain('Book the hall You · 5d · asked 3×');
    expect(text.match(/asked \d+×/g)).toHaveLength(1);
    expect(text).toContain('Asked again 2 asked for more than once');
  });

  it('shows ten todos’ time, and a control for the rest', () => {
    const report = sampleReport();
    report.time.todos = Array.from({ length: 13 }, (_, index) => ({ key: `PECK-${index}`, title: `Chore ${index}.`, askedBy: null, countedSeconds: 600 }));
    const markup = draw({ report });
    expect(markup).toContain('Chore 9.');
    expect(markup).not.toContain('Chore 10.');
    expect(markup).toContain('Show 3 more');
    expect(draw()).not.toContain('more</button>');
  });

  it('says a period had nothing in it, with zeros and no broken parts', () => {
    const text = words(draw({ report: emptyReport() }));
    expect(text).toContain('Nothing happened in this period.');
    expect(text).toContain('Came in 0');
    expect(text).toContain('Went out 0 0 done · 0 dropped');
    expect(text).toContain('Time 0');
    expect(text).toContain('Asked again 0 asked for more than once');
    expect(text).toContain('Nothing was left open.');
    expect(text).toContain('No time was kept in this period.');
    expect(words(draw())).not.toContain('Nothing happened');
  });

  it('hides the bars from a screen reader, whose words say the same', () => {
    const markup = draw();
    expect(markup.match(/class="peck-report-bar" aria-hidden="true"/g)).toHaveLength(8);
    expect(words(markup)).toContain('Theo 2 in · 2 out');
  });
});

describe('PeriodControl', () => {
  const control = (chosen: Period) => renderToStaticMarkup(<PeriodControl period={chosen} now={now} onChoose={vi.fn()} />);

  it('is one named group with the chosen one pressed', () => {
    const markup = control(period);
    expect(markup).toContain('role="group" aria-label="Period"');
    expect(markup).toMatch(/aria-pressed="true">Last week</);
    expect(markup.match(/aria-pressed="true"/g)).toHaveLength(1);
    expect(markup).not.toContain('type="date"');
  });

  it('shows the device’s date fields, filled, for picked dates', () => {
    const markup = control({ kind: 'range', first: '2026-11-03', last: '2026-11-14' });
    expect(markup).toContain('type="date" value="2026-11-03"');
    expect(markup).toContain('type="date" value="2026-11-14"');
    expect(markup).toMatch(/aria-pressed="true" aria-expanded="true">Pick dates</);
  });
});

describe('ReportWaiting', () => {
  it('says a report needs signal', () => {
    expect(renderToStaticMarkup(<ReportWaiting state="no-signal" onRetry={vi.fn()} />)).toContain('A report needs signal.');
  });
});
