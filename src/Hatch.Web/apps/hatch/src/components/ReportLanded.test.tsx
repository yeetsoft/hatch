import { describe, expect, it, vi } from 'vitest';
import { marked } from 'marked';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ReportLanded } from './ReportLanded';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionProgress, AmbitionReport, AmbitionReportRow, Status } from '../types';

/* The report's landed list rendered from props: which groups, which words and
   which links are checked as text. How it lies and what colour it is are the
   driver case's. The sanitiser needs a real DOM, which this runner has not, so
   the markdown is parsed alone - enough to see the note go through it. */
vi.mock('../lib/markdown', () => ({
  renderMarkdown: (source: string) => marked.parse(source, { async: false }),
}));

const NOW = new Date('2026-11-29T12:00:00Z');

const column = (id: number, name: string, over: Partial<Status> = {}): Status =>
  ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, isImplementation: false, ...over }) as Status;

const COLUMNS = [column(1, 'Zeta'), column(2, 'Mu', { isImplementation: true }), column(3, 'Omega', { isTerminal: true })];

const row = (key: string, title: string, progress: Partial<AmbitionProgress> = {}): AmbitionReportRow =>
  ({
    progress: {
      key,
      title,
      period: { delivered: [], epics: [], stories: [] },
      openEpics: [],
      capabilities: [],
      ...progress,
    },
  }) as unknown as AmbitionReportRow;

const PAY = row('HA-1', 'Pay by card', {
  period: {
    delivered: [],
    epics: [
      {
        key: 'HA-10',
        title: 'Card form',
        closedAt: '2026-11-20T12:00:00Z',
        releaseNote: 'Customers can **pay by card**.\n\n- in one step',
        serves: [1],
        servesHolding: [1],
      },
      {
        key: 'HA-12',
        title: 'Receipts',
        closedAt: '2026-11-18T12:00:00Z',
        releaseNote: null,
        serves: [],
        servesHolding: [],
      },
    ],
    stories: [
      { key: 'HA-21', title: 'Refund a sale', closedAt: '2026-11-21T12:00:00Z', epicKey: 'HA-20', releaseNote: null },
      { key: 'HA-11', title: 'Type a card', closedAt: '2026-11-19T12:00:00Z', epicKey: 'HA-10', releaseNote: null },
    ],
  },
  openEpics: [
    {
      key: 'HA-20',
      title: 'Refunds',
      filedOn: '2026-11-12',
      statusId: 2,
      statusName: 'Mu',
      waitsOnPerson: false,
      why: null,
      serves: [2],
    },
  ],
  capabilities: [
    { position: 1, statement: 'A customer pays by card', state: 'delivered' },
    { position: 2, statement: 'A sale can be refunded', state: 'in-progress' },
  ] as AmbitionProgress['capabilities'],
});

const QUIET = row('HA-2', 'Nothing yet');

const report = (rows: AmbitionReportRow[]) => ({ ambitions: rows }) as unknown as AmbitionReport;

const render = (
  read: AmbitionReport | null,
  { reader = 'client', statuses = COLUMNS }: { reader?: Reader; statuses?: Status[] } = {},
) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ReportLanded report={read} reader={reader} now={NOW} offsetMinutes={0} statuses={statuses} />
    </MemoryRouter>,
  );

const count = (html: string, what: string) => html.split(what).length - 1;
const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');

describe('what landed, written for the client', () => {
  const html = render(report([PAY, QUIET]));

  it('is a section headed What landed, with a group for the ambition that landed something', () => {
    expect(html).toMatch(/<section class="hatch-ambition-landed" aria-labelledby="[^"]+"><h3[^>]*>Landed in these two weeks<\/h3>/);
    expect(count(html, 'class="hatch-ambition-landed__group"')).toBe(1);
    expect(html).not.toContain('Nothing yet');
    expect(text(html)).toContain('|Pay by card|2 epics shipped, 2 stories landed|');
  });

  it('says each shipped epic with a tick, the word Shipped, its day and its title', () => {
    expect(count(html, 'class="hatch-ambition-landed__tick" aria-hidden="true"')).toBe(2);
    expect(count(html, '<span class="hatch-visually-hidden">Shipped</span>')).toBe(2);
    expect(text(html)).toContain('|Shipped|20 Nov|Card form|');
    expect(text(html)).toContain('|Shipped|18 Nov|Receipts|');
  });

  it('renders the release note as markdown, whole, and nothing where an epic has none', () => {
    expect(count(html, 'class="hatch-ambition-landed__note"')).toBe(1);
    expect(html).toContain('<strong>pay by card</strong>');
    expect(html).toContain('<li>in one step</li>');
    expect(html).not.toContain('>More<');
  });

  it('lists the stories under their epic, each with its day', () => {
    expect(text(html.slice(html.indexOf('Card form'), html.indexOf('Receipts')))).toContain('|19 Nov|Type a card|');
  });

  it('draws the open epic after them with the chart’s chip and its stories', () => {
    expect(html.indexOf('Receipts')).toBeLessThan(html.indexOf('Refunds'));
    expect(html).toContain(
      '<span class="hatch-ambition-chip"><span class="hatch-ambition-chip__dot hatch-ambition-lane__epic-dot"></span>Building</span>',
    );
    expect(text(html.slice(html.indexOf('Refunds')))).toContain('|21 Nov|Refund a sale|');
  });

  it('draws a green badge for a shipped epic and a blue one for an open epic, each named and focusable', () => {
    expect(html).toMatch(
      /landed__badge--holds" tabindex="0" role="img" aria-label="Capability 1: A customer pays by card, Delivered"/,
    );
    expect(html).toMatch(
      /landed__badge--flight" tabindex="0" role="img" aria-label="Capability 2: A sale can be refunded, In progress"/,
    );
    expect(html).toContain('<span class="hatch-ambition-landed__number">1</span>');
  });

  it('has no key and no link to an issue', () => {
    expect(html).not.toMatch(/HA-\d/);
    expect(html).not.toContain('href="/issues/');
  });
});

describe('what landed, written for the team', () => {
  const html = render(report([PAY]), { reader: 'team' });

  it('puts each key beside its title, linking to the issue', () => {
    for (const [key, title] of [
      ['HA-1', 'Pay by card'],
      ['HA-10', 'Card form'],
      ['HA-11', 'Type a card'],
      ['HA-12', 'Receipts'],
      ['HA-20', 'Refunds'],
      ['HA-21', 'Refund a sale'],
    ]) {
      expect(html).toMatch(
        new RegExp(`href="/issues/${key}"[^>]*>${title} <span class="hatch-ambition-lane__key">${key}</span></a>`),
      );
    }
  });

  it('says the team’s state words and the column’s own name', () => {
    expect(html).toContain('A customer pays by card, holds"');
    expect(html).toContain('A sale can be refunded, in flight"');
    expect(text(html)).toContain('|Mu|');
  });
});

describe('where there is little to draw', () => {
  it('says nothing landed in the period', () => {
    const html = render(report([QUIET]));

    expect(text(html)).toContain('|Landed in these two weeks|Nothing landed in this period.|');
    expect(html).not.toContain('hatch-ambition-landed__group');
  });

  it('draws the shipped epics and no open one until the columns are in hand', () => {
    const html = render(report([PAY]), { statuses: [] });

    expect(html).toContain('Card form');
    expect(html).not.toContain('Refunds');
    expect(text(html)).toContain('|2 epics shipped, 1 story landed|');
  });

  it('draws nothing, rather than saying nothing landed, where only open epics did and there are no columns', () => {
    const only = row('HA-3', 'Open only', {
      ...PAY.progress,
      period: { ...PAY.progress.period, epics: [] },
    });

    expect(render(report([only]), { statuses: [] })).toBe('');
    expect(render(report([only]))).toContain('Refunds');
  });

  it('draws nothing for a report that is on its way or counts no ambition', () => {
    expect(render(null)).toBe('');
    expect(render(report([]))).toBe('');
  });
});
