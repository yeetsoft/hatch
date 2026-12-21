import { afterEach, describe, expect, it, vi } from 'vitest';
import { marked } from 'marked';
import { renderToStaticMarkup } from 'react-dom/server';
import { prerender } from 'react-dom/static';
import { MemoryRouter } from 'react-router-dom';
import { ThemeProvider } from '@hatch/ui';
import { App } from '../App';
import { AmbitionReportBody } from '../components/AmbitionReport';
import type { PrintedReport } from '../lib/printedReport';
import { paperDefinitions } from '../lib/reportDefinitions';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionReport, AmbitionReportRow, Project, Status } from '../types';
import { PrintedSheet } from './AmbitionsPrintPage';

/* No DOM runner: the sheet is rendered from one object, so which sections each
   page holds, in what order and in what words is checked as text. How it lies on
   the paper is the driver case's. */

/* The app is imported whole, and reaches the client logger, which reads `window`
   and more as it loads. Nothing here logs. The sanitiser needs a real DOM, so
   the markdown is parsed alone. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));
vi.mock('../lib/markdown', () => ({
  renderMarkdown: (source: string) => marked.parse(source, { async: false }),
}));

afterEach(() => vi.unstubAllGlobals());

const WRITTEN = new Date(2026, 10, 29, 12, 0);

const column = (id: number, name: string, over: Partial<Status> = {}): Status =>
  ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, isImplementation: false, color: null, ...over }) as Status;

const COLUMNS = [column(1, 'Zeta'), column(2, 'Mu', { isImplementation: true }), column(3, 'Omega', { isTerminal: true })];

const row = (key: string, title: string, progress: Record<string, unknown> = {}): AmbitionReportRow =>
  ({
    progress: {
      key,
      title,
      projectKey: 'ALP',
      summary: `${title}, in a sentence.`,
      startedAt: '2026-10-01T12:00:00Z',
      from: '2026-11-16T00:00:00Z',
      deliveries: [],
      period: { delivered: [], epics: [], stories: [] },
      now: { likely: null, reason: 'too-early', needs: 3 },
      atStart: { likely: null },
      moved: null,
      openEpics: [],
      capabilities: [],
      ...progress,
    },
    finishedOn: null,
    budget: { budgetUsd: null, spentUsd: 0, unpricedSessions: 0, spent: false },
    reason: null,
    capabilities: { total: 2, holds: 1, inFlight: 0, waitsOnPerson: 1, notStarted: 0 },
  }) as unknown as AmbitionReportRow;

const PAY = row('ALP-1', 'Pay by card', {
  projectNote: { note: 'A good fortnight.', writtenBy: 'Ana', writtenAt: '2026-11-27T12:00:00Z' },
  capabilities: [
    { id: 1, position: 1, shortName: '', statement: 'A customer pays by card', state: 'delivered' },
    { id: 2, position: 2, shortName: '', statement: 'A sale can be refunded', state: 'waiting' },
  ],
  period: {
    delivered: [],
    epics: [
      {
        key: 'ALP-10',
        title: 'Card form',
        closedAt: '2026-11-20T12:00:00Z',
        releaseNote: 'Customers can **pay by card**.',
        serves: [1],
        servesHolding: [1],
      },
    ],
    stories: [
      { key: 'ALP-21', title: 'Refund a sale', closedAt: '2026-11-21T12:00:00Z', epicKey: 'ALP-20', releaseNote: null },
      { key: 'ALP-11', title: 'Type a card', closedAt: '2026-11-19T12:00:00Z', epicKey: 'ALP-10', releaseNote: null },
    ],
  },
  openEpics: [
    {
      key: 'ALP-20',
      title: 'Refunds',
      filedOn: '2026-11-12',
      statusId: 2,
      statusName: 'Mu',
      waitsOnPerson: false,
      why: null,
      serves: [2],
    },
  ],
});

const REPORT = {
  to: WRITTEN.toISOString(),
  readAt: WRITTEN.toISOString(),
  ambitions: [PAY, row('ALP-2', 'Count the stock')],
  totals: {
    capabilities: { total: 4, holds: 2, inFlight: 0, waitsOnPerson: 2, notStarted: 0 },
    deliveredInPeriod: 1,
    openEpics: 1,
    shippedEpics: 1,
    shippedStories: 2,
    next: null,
    spentUsd: 12,
    budgetUsd: 100,
    withoutBudget: 0,
    unpricedSessions: 0,
  },
  comingUp: [{ key: 'ALP-3', title: 'Same day invoices', stage: 'ready', capabilities: 4, summary: 'Invoices go out today.' }],
  summary: { client: 'Two ambitions are running.', team: 'Two ambitions are running, says the team.' },
} as unknown as AmbitionReport;

const printed = (over: Partial<PrintedReport> = {}): PrintedReport => ({
  report: REPORT,
  statuses: COLUMNS,
  projects: [{ key: 'ALP', name: 'Alpha', color: null, logo: 'data:image/png;base64,AAAA' }],
  isScoped: true,
  scopeKeys: ['ALP'],
  covering: '2w',
  reader: 'client',
  written: WRITTEN.toISOString(),
  offsetMinutes: -WRITTEN.getTimezoneOffset(),
  ...over,
});

/* No router: nothing on paper links anywhere, so nothing on it needs one. */
const draw = (reader: Reader = 'client', over: Partial<PrintedReport> = {}) =>
  renderToStaticMarkup(<PrintedSheet data={printed({ reader, ...over })} />);

const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');
const pages = (html: string) => html.split('<div class="hatch-paper__page').slice(1);
const inOrder = (html: string, ...parts: string[]) => {
  const at = parts.map((part) => html.indexOf(part));
  expect(at.every((i) => i >= 0), `${parts.join(', ')} at ${at.join(', ')}`).toBe(true);
  expect(at).toEqual([...at].sort((a, b) => a - b));
};

describe.each(['client', 'team'] as const)('the sheet on paper, written for the %s', (reader) => {
  const html = draw(reader);
  const [first, next] = pages(html);

  it('opens with the masthead, with the logo it was given', () => {
    expect(text(first)).toContain('|Progress report|Alpha|29 November 2026|Covering 16 – 29 November 2026|');
    expect(first).toContain('src="data:image/png;base64,AAAA"');
  });

  it('holds on page 1 the summary, note, figures, chart, shipped epics and definitions, in order', () => {
    inOrder(
      first,
      'hatch-ambition-report-masthead',
      'hatch-ambition-report-summary',
      'A good fortnight.',
      'hatch-ambition-report-figures',
      'hatch-ambition-lanes',
      '<strong>pay by card</strong>',
      'How to read this report',
      'Board read on',
    );
    expect(first).not.toContain('Type a card');
    expect(first).not.toContain('hatch-ambition-card__');
  });

  it('draws the shipped epic’s badge with its statement beside it', () => {
    expect(first).toContain('<span class="hatch-ambition-landed__badge-words" aria-hidden="true">A customer pays by card</span>');
  });

  it('defines the first two words and not the third', () => {
    const terms = [...first.matchAll(/<dt>([^<]*)<\/dt>/g)].map((m) => m[1]);

    expect(terms).toEqual([reader === 'team' ? 'Holds.' : 'Delivered.', 'Likely done.']);
  });

  it('draws no open-epic row', () => {
    /* The cards share the chip's dot, so the row itself is what is looked for. */
    expect(html).not.toContain('hatch-ambition-lane__epics');
    expect(html).not.toContain('An open epic');
  });

  it('holds on page 2 the cards, every landed story and what is coming up, in order', () => {
    inOrder(next, 'class="hatch-ambition-cards"', 'class="hatch-ambition-landed"', 'class="hatch-ambition-coming"');
    const landed = next.slice(next.indexOf('class="hatch-ambition-landed"'), next.indexOf('class="hatch-ambition-coming"'));
    inOrder(landed, 'Pay by card', 'Refund a sale', 'Type a card');
    expect(landed).not.toContain('hatch-ambition-landed__note');
  });

  it('says after each run of waiting capabilities that they wait', () => {
    const states = ['waiting', 'waiting', 'delivered', 'waiting'];
    const capabilities = states.map((state, i) => ({
      id: i + 1,
      position: i + 1,
      shortName: '',
      statement: `Part ${i + 1}`,
      state,
    }));
    const report = { ...REPORT, ambitions: [row('ALP-1', 'Pay by card', { capabilities })] } as AmbitionReport;
    const drawn = draw(reader, { report });

    expect(drawn.match(/hatch-ambition-card__dot-word/g)).toHaveLength(2);
  });

  it('says beside a waiting capability that it waits', () => {
    expect(next).toContain(
      `hatch-ambition-card__dot-word" aria-hidden="true">Waiting on a ${reader === 'team' ? 'person' : 'decision'}</span>`,
    );
  });

  it('lists what is coming up by title alone', () => {
    const coming = next.slice(next.indexOf('class="hatch-ambition-coming"'));

    expect(coming).toContain('Same day invoices');
    expect(coming).not.toContain('Invoices go out today.');
    expect(coming).not.toContain('4 capabilities');
  });

  it('has nothing to press', () => {
    expect(html).not.toMatch(/<(a|button|select|input)\b/);
    expect(html).not.toContain('aria-label="View"');
  });

  it('is not ready until it has drawn', () => {
    expect(html).not.toContain('data-ready');
  });

  /* The same components given the same read: a word the screen does not say is a
     word the paper made up. */
  it('says nothing Report mode does not say for the same instant', () => {
    const screen = renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody
          projects={[{ id: 1, key: 'ALP', name: 'Alpha', color: null, logoUpdatedAt: null } as Project]}
          isScoped
          now={WRITTEN}
          reader={reader}
          report={REPORT}
          statuses={COLUMNS}
          onView={() => {}}
        />
      </MemoryRouter>,
    );
    const said = (markup: string) =>
      new Set(
        [...markup.replace(/aria-label="[^"]*"/g, '').matchAll(/>([^<>]+)</g)].map((m) => m[1].trim()).filter(Boolean),
      );
    const onScreen = said(screen);
    /* A badge's statement and a waiting dot's state are words the screen says
       in a tooltip, which a static render leaves out. */
    const fromATooltip = ['A customer pays by card', `Waiting on a ${reader === 'team' ? 'person' : 'decision'}`];
    /* The two definitions are the paper's own, shorter than the screen's: the same
       meaning in fewer words, so that the first page can hold them. */
    const shorter = paperDefinitions(reader).map(({ text }) => text.replace(/"/g, '&quot;'));

    expect(
      [...said(html)].filter((words) => !onScreen.has(words) && !fromATooltip.includes(words) && !shorter.includes(words)),
    ).toEqual([]);
  });
});

describe('a report that names its dates', () => {
  const html = draw('client', {
    covering: 'dates',
    dates: { from: new Date(2026, 9, 1, 9, 0).toISOString(), to: new Date(2026, 9, 11, 9, 0).toISOString() },
  });
  const [first, next] = pages(html);

  it('dates the masthead with the day the period ended in, and names the period', () => {
    expect(text(first)).toContain('|Progress report|Alpha|11 October 2026|Covering 2 – 11 October 2026|');
  });

  it('says the period in its own words on both pages', () => {
    expect(text(first)).toContain('|Shipped from 2 to 11 October|');
    expect(text(first)).toContain('|Landed from 2 to 11 October|');
    expect(text(next)).toContain('|Landed from 2 to 11 October|');
  });
});

describe('a report with nothing for page 2', () => {
  it('leaves that page empty, so it takes no sheet', () => {
    const empty = { ...REPORT, ambitions: [], comingUp: [] } as AmbitionReport;

    expect(draw('client', { report: empty, projects: [] })).toContain(
      '<div class="hatch-paper__page hatch-paper__page--next"></div>',
    );
  });
});

describe('the address', () => {
  /* The page is a lazy chunk (lazyPages.ts): `prerender` waits for it. */
  const at = async (address: string) => {
    const { prelude } = await prerender(
      <ThemeProvider>
        <MemoryRouter initialEntries={[address]}>
          <App />
        </MemoryRouter>
      </ThemeProvider>,
    );
    return await new Response(prelude).text();
  };

  it('draws the injected report alone, with none of the app around it', async () => {
    vi.stubGlobal('window', { __hatchReport: printed(), matchMedia: () => ({ matches: false }) });
    const html = await at('/ambitions/print');

    expect(html).toContain('hatch-paper');
    /* The printer's footer carries these words once on each sheet; the body does not. */
    expect(html).not.toContain('Prepared with Hatch');
    expect(html).not.toContain('hatch-topbar');
    expect(html).not.toContain('hatch-app');
  });
});
