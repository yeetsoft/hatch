import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import type { PrintedClientReport } from '../lib/printedClientReport';
import { emptyReport, sampleReport } from '../lib/reportSamples';
import { ClientReportPrintPage, PrintedSheet } from './ClientReportPrintPage';

/* No DOM runner: the sheet is rendered from one object, so what it draws and in what words is
   checked as text. How it lies on the paper is the driver case's. */

afterEach(() => vi.unstubAllGlobals());

const data = (over: Partial<PrintedClientReport> = {}): PrintedClientReport => ({
  listName: 'Fern Street',
  report: sampleReport(),
  period: { kind: 'week', first: '2026-11-30', last: '2026-12-06' },
  readAt: '2026-12-07T12:00:00Z',
  ownerName: 'Mary',
  hours: false,
  ...over,
});

const draw = (over: Partial<PrintedClientReport> = {}) => renderToStaticMarkup(<PrintedSheet data={data(over)} />);
const words = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/\s+/g, ' ');

describe('<PrintedSheet>', () => {
  it('draws the list name, then the period words, then the client report', () => {
    const html = draw();

    expect(html.indexOf('Fern Street')).toBeLessThan(html.indexOf('Week of 30 Nov'));
    expect(html.indexOf('Week of 30 Nov')).toBeLessThan(html.indexOf('peck-client-report'));
  });

  it('draws every todo of a group, with no link and no button', () => {
    const html = draw();

    expect(html).not.toMatch(/<(a|button)\b/);
    expect(html).toContain('Print the notice');
    expect(html).toContain('Paint the door');
  });

  it('draws a shipped ticket as plain text', () => {
    const html = draw();

    expect(words(html)).toContain('A first ticket');
  });

  it('wears the day look', () => {
    expect(draw()).toContain('data-look="day"');
  });

  it('is not ready until it has drawn', () => {
    expect(draw()).not.toContain('data-ready');
  });

  it('includes the hours only where the server sent them', () => {
    const withoutHours = draw({ hours: false, report: { ...sampleReport(), time: { countedSeconds: 0, people: [], todos: [] } } });
    const withHours = draw({ hours: true, report: { ...sampleReport(), time: { countedSeconds: 5400, people: [], todos: [] } } });

    expect(words(withoutHours)).not.toMatch(/went into the work/);
    expect(words(withHours)).toContain('went into the work');
  });

  it('says nothing of what was left out', () => {
    const html = draw({ report: { ...sampleReport(), leftOut: { todos: 3, countedSeconds: 7800 } } });

    expect(html).not.toContain('left out');
    expect(html).not.toContain('peck-client-panel');
  });

  it('says the period in its own words for a month and a range', () => {
    expect(draw({ period: { kind: 'month', first: '2026-11-01', last: '2026-11-30' } })).toContain('November');
    expect(draw({ period: { kind: 'range', first: '2026-11-03', last: '2026-11-14' } })).toContain('3 to 14 Nov');
  });
});

describe('<ClientReportPrintPage>', () => {
  it('draws nothing where nothing was injected', () => {
    vi.stubGlobal('window', {});

    expect(renderToStaticMarkup(<ClientReportPrintPage />)).not.toContain('peck-client-report');
  });

  it('draws the injected report', () => {
    vi.stubGlobal('window', { __peckReport: data() });

    expect(renderToStaticMarkup(<ClientReportPrintPage />)).toContain('Fern Street');
  });
});

describe('an empty report', () => {
  it('says nothing was delivered, and draws neither section', () => {
    const html = draw({ report: emptyReport() });

    expect(words(html)).toContain('Nothing was delivered in the week of 30 Nov.');
    expect(html).not.toContain('Delivered');
    expect(html).not.toContain('Shipped by engineering');
  });
});
