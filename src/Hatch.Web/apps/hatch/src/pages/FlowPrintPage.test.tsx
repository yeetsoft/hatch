import { afterEach, describe, expect, it, vi } from 'vitest';
import { marked } from 'marked';
import { renderToStaticMarkup } from 'react-dom/server';
import { ThemeProvider } from '@hatch/ui';
import { readInjectedFlow, type PrintedFlow } from '../lib/printedFlow';
import type { CumulativeFlow, Status } from '../types';
import { FlowPrintPage, PrintedFlowSheet } from './FlowPrintPage';

/* No DOM runner: the sheet is rendered from one object, so which charts it holds,
   in what order and in what words is checked as text. How wide it lies and
   whether it is marked ready is the driver case's. */

/* The page reaches the client logger through the bundle it sits in. Nothing here
   logs. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));
vi.mock('../lib/markdown', () => ({
  renderMarkdown: (source: string) => marked.parse(source, { async: false }),
}));

afterEach(() => vi.unstubAllGlobals());

const status = (id: number, name: string): Status =>
  ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, isImplementation: false, color: null }) as unknown as Status;

const STATUSES = [status(1, 'Zeta'), status(2, 'Mu'), status(3, 'Omega')];

const answer = (over: Partial<CumulativeFlow> = {}): CumulativeFlow => ({
  from: '2026-10-01T00:00:00.000Z',
  to: '2026-10-11T00:00:00.000Z',
  stepMinutes: 1440,
  columns: [1, 2, 3],
  projects: [],
  points: [{ at: '2026-10-02T00:00:00.000Z', counts: [4, 2, 1], projectCounts: [] }],
  unresolved: 0,
  ...over,
});

const flow = (titles: string[]): PrintedFlow => ({
  charts: titles.map((title) => ({ title, answer: answer() })),
  statuses: STATUSES,
  offsetMinutes: 0,
  written: '2026-10-06T00:00:00Z',
});

const MESSAGE = 'No flow charts were given.';
const draw = (data: PrintedFlow): string => renderToStaticMarkup(<PrintedFlowSheet data={data} />);
const page = (): string =>
  renderToStaticMarkup(
    <ThemeProvider>
      <FlowPrintPage />
    </ThemeProvider>,
  );
const titles = (html: string): string[] =>
  [...html.matchAll(/<h2 class="hatch-flow-print__title">([^<]*)<\/h2>/g)].map((m) => m[1]);
const count = (html: string, needle: string): number => html.split(needle).length - 1;

describe('the sheet', () => {
  it('draws three charts under their titles, in the order given', () => {
    const html = draw(flow(['Last 4 hours', 'Last 24 hours', 'Last 7 days']));

    expect(titles(html)).toEqual(['Last 4 hours', 'Last 24 hours', 'Last 7 days']);
    expect(count(html, 'class="hatch-cumulative-flow"')).toBe(3);
  });

  it('draws a legend of the column names under each chart', () => {
    const html = draw(flow(['A', 'B', 'C']));

    for (const name of ['Zeta', 'Mu', 'Omega']) expect(count(html, `>${name}<`)).toBeGreaterThanOrEqual(3);
  });

  it('draws two charts when given two', () => {
    const html = draw(flow(['Last 4 hours', 'Last 24 hours']));

    expect(titles(html)).toEqual(['Last 4 hours', 'Last 24 hours']);
    expect(count(html, 'class="hatch-cumulative-flow"')).toBe(2);
  });

  it('is labelled, and is not ready before anything has painted', () => {
    const html = draw(flow(['A']));

    expect(html).toContain('aria-label="Flow charts"');
    expect(html).not.toContain('data-ready');
  });
});

describe('the page', () => {
  it('draws the injected charts', () => {
    vi.stubGlobal('window', { __hatchFlow: flow(['Last 4 hours']), matchMedia: () => ({ matches: false }) });
    const html = page();

    expect(titles(html)).toEqual(['Last 4 hours']);
    expect(html).not.toContain(MESSAGE);
  });

  it('says so, with no ready mark, when nothing was given', () => {
    vi.stubGlobal('window', { matchMedia: () => ({ matches: false }) });
    const html = page();

    expect(html).toContain(MESSAGE);
    expect(html).not.toContain('data-ready');
    expect(html).not.toContain('hatch-flow-print"');
  });
});

describe('readInjectedFlow', () => {
  it('is null for an object with no charts', () => {
    vi.stubGlobal('window', { __hatchFlow: {} });

    expect(readInjectedFlow()).toBeNull();
  });

  it('is null with no window', () => {
    vi.stubGlobal('window', undefined);

    expect(readInjectedFlow()).toBeNull();
  });

  it('is the object when it has charts', () => {
    const data = flow(['A']);
    vi.stubGlobal('window', { __hatchFlow: data });

    expect(readInjectedFlow()).toBe(data);
  });
});
