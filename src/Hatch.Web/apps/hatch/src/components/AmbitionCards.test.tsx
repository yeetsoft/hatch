import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AmbitionCards } from './AmbitionCards';
import type { Reader } from '../lib/reportSettings';
import type {
  AmbitionProgress,
  AmbitionProgressCapability,
  AmbitionProgressEpic,
  AmbitionReport,
  AmbitionReportRow,
  CapabilityState,
  Status,
} from '../types';

/* No DOM runner: the cards are rendered from props, so what each card says is
   checked as text. Where they stand, the colours and the tooltips are the
   driver case's. */

const NOW = new Date('2026-11-29T12:00:00Z');

const column = (id: number, name: string, over: Partial<Status> = {}): Status =>
  ({ id, name, sortOrder: id, isTerminal: false, isDeferred: false, isImplementation: false, ...over }) as Status;

const COLUMNS = [column(1, 'Zeta'), column(2, 'Mu', { isImplementation: true }), column(3, 'Beta')];

const capability = (position: number, state: CapabilityState, statement: string, shortName = statement) =>
  ({ id: position, position, shortName, statement, state }) as AmbitionProgressCapability;

const epic = (key: string, title: string, over: Partial<AmbitionProgressEpic> = {}): AmbitionProgressEpic => ({
  key,
  title,
  filedOn: '2026-11-12',
  statusId: 2,
  statusName: 'Mu',
  waitsOnPerson: false,
  why: null,
  serves: [],
  ...over,
});

const row = (
  key: string,
  title: string,
  progress: Partial<AmbitionProgress> = {},
  over: Partial<AmbitionReportRow> = {},
): AmbitionReportRow =>
  ({
    progress: {
      key,
      title,
      startedAt: '2026-11-03T09:00:00Z',
      now: {
        likely: { from: '2026-12-25T12:00:00Z', to: '2026-12-30T12:00:00Z', basis: 'both' },
        reason: null,
        needs: null,
      },
      moved: { kind: 'sooner', days: 12 },
      period: { delivered: [{ id: 1 }, { id: 2 }, { id: 3 }] },
      openEpics: [],
      capabilities: [
        capability(1, 'delivered', 'A donor can pay by card', 'Card form'),
        capability(2, 'in-progress', 'Receipts are sent'),
        capability(3, 'waiting', 'Refunds are possible'),
        capability(4, 'not-started', 'Tax rules apply'),
      ],
      summary: 'Donors give by card.',
      ...progress,
    } as unknown as AmbitionProgress,
    finishedOn: null,
    capabilities: { total: 4, holds: 1, inFlight: 1, waitsOnPerson: 1, notStarted: 1 },
    budget: { budgetUsd: 30, spentUsd: 12.5, unpricedSessions: 0, spent: false },
    reason: null,
    ...over,
  }) as AmbitionReportRow;

const report = (...rows: AmbitionReportRow[]) => ({ ambitions: rows }) as unknown as AmbitionReport;

const cards = (
  value: AmbitionReport | null,
  {
    reader = 'client',
    statuses = COLUMNS,
    scopeKeys = [],
  }: { reader?: Reader; statuses?: Status[]; scopeKeys?: string[] } = {},
) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <AmbitionCards
        report={value}
        reader={reader}
        now={NOW}
        offsetMinutes={0}
        statuses={statuses}
        scopeKeys={scopeKeys}
      />
    </MemoryRouter>,
  );

const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');
const count = (html: string, what: string) => html.split(what).length - 1;

describe('a client card', () => {
  const html = cards(report(row('HA-1', 'Pay by card', { openEpics: [epic('HA-11', 'Card form')] })));

  it('opens with the title as a link, the chart’s chip and the summary', () => {
    expect(html).toContain('<a href="/issues/HA-1" data-discover="true">Pay by card</a>');
    expect(text(html)).toContain('|12 days sooner|');
    expect(text(html)).toContain('|Donors give by card.|');
  });

  it('shows no key and no money, and says Started', () => {
    expect(html).not.toContain('HA-1<');
    expect(html).not.toContain('HA-11');
    expect(html).not.toContain('$');
    expect(text(html)).toContain('|Started|3 Nov|');
    expect(html).not.toContain('Spent');
  });

  it('draws a numbered dot for each capability, spoken, in the client’s words', () => {
    expect(count(html, 'class="hatch-ambition-card__dot ')).toBe(4);
    expect(html).toContain('aria-label="Capability 1. Card form. A donor can pay by card. Delivered."');
    expect(html).toContain('aria-label="Capability 3. Refunds are possible. Waiting on a decision."');
    expect(html).toContain('hatch-ambition-card__dot--holds');
    expect(html).toContain('hatch-ambition-card__dot--in-flight');
    expect(html).toContain('hatch-ambition-card__dot--waiting');
    expect(html).toContain('hatch-ambition-card__dot--not-started');
    expect(html.match(/tabindex="0"/g)).toHaveLength(4);
  });

  it('says the count, what is open and the three facts', () => {
    expect(text(html)).toContain('|1 of 4: 1 delivered · 1 in progress · 1 waiting on a decision · 1 not started|');
    expect(text(html)).toContain('|Card form|Building|');
    expect(text(html)).toContain('|Likely done|25 – 30 Dec|');
    expect(text(html)).toContain("|Since the period&#x27;s start|+3 delivered|");
  });

  it('leaves its chips to be read', () => {
    expect(html).toContain('<span class="hatch-ambition-chip"><span');
    expect(html).not.toContain('class="hatch-ambition-chip" aria-hidden');
  });
});

describe('a team card', () => {
  const html = cards(report(row('HA-1', 'Pay by card', { openEpics: [epic('HA-11', 'Card form')] })), {
    reader: 'team',
    scopeKeys: ['HA'],
  });

  it('puts the key beside the title and keeps the scope on the link', () => {
    expect(html).toContain('<a href="/issues/HA-1?scope=HA" data-discover="true">Pay by card</a>');
    expect(text(html)).toContain('| HA-1|');
    expect(text(html)).toContain('|Card form| HA-11|Mu|');
  });

  it('says what was spent, and the board’s words', () => {
    expect(text(html)).toContain('|Spent|$12.50 of $30.00|');
    expect(text(html)).toContain('|1 of 4: 1 holds · 1 in flight · 1 waiting on a person · 1 not started|');
    expect(text(html)).toContain('|+3 hold|');
    expect(html).toContain('aria-label="Capability 3. Refunds are possible. Waiting on a person."');
    expect(html).not.toContain('Started');
  });
});

describe('the Now list', () => {
  it('says nothing is open where no epic is', () => {
    expect(text(cards(report(row('HA-1', 'Pay by card'))))).toContain('|Nothing open right now.|');
  });

  it('draws a waiting epic’s chip in the waiting colour', () => {
    const html = cards(
      report(row('HA-1', 'Pay by card', { openEpics: [epic('HA-11', 'Card form', { waitsOnPerson: true })] })),
    );

    expect(text(html)).toContain('|Card form|Waiting on a decision|');
    expect(html).toContain('hatch-ambition-chip__dot hatch-ambition-waiting');
  });

  it('leaves the chip off a client’s epic where the columns have not arrived', () => {
    const html = cards(report(row('HA-1', 'Pay by card', { openEpics: [epic('HA-11', 'Card form')] })), {
      statuses: [],
    });

    expect(text(html)).toContain('|Card form|');
    expect(text(html)).not.toContain('Building');
    expect(text(html)).not.toContain('Up next');
  });
});

describe('the rest of a card', () => {
  it('says the reason for a move at its foot, as a sentence', () => {
    const html = cards(report(row('HA-1', 'Pay by card', {}, { reason: '2 capabilities were added on 8 January' })));

    expect(html).toContain('<p class="hatch-ambition-card__reason">2 capabilities were added on 8 January.</p>');
  });

  it('draws no reason where the scope did not move', () => {
    expect(cards(report(row('HA-1', 'Pay by card')))).not.toContain('hatch-ambition-card__reason');
  });

  it('says too early to say for an ambition with no range', () => {
    const html = cards(
      report(
        row('HA-1', 'Pay by card', {
          now: { likely: null, reason: 'too-early', needs: 2 } as AmbitionProgress['now'],
          moved: null,
        }),
      ),
    );

    expect(text(html)).toContain('|Likely done|Too early to say|');
  });

  it('says Complete for an ambition whose every capability is delivered', () => {
    const html = cards(
      report(
        row(
          'HA-1',
          'Pay by card',
          { now: { likely: null, reason: 'complete', needs: null } as AmbitionProgress['now'], moved: null },
          { capabilities: { total: 4, holds: 4, inFlight: 0, waitsOnPerson: 0, notStarted: 0 } },
        ),
      ),
    );

    expect(text(html)).toContain('|Likely done|Complete|');
    expect(text(html)).toContain('|4 of 4: 4 delivered|');
  });

  it('draws no dots and says so for an ambition with no capability', () => {
    const html = cards(
      report(
        row(
          'HA-1',
          'Pay by card',
          { capabilities: [], period: { delivered: [] } as unknown as AmbitionProgress['period'] },
          { capabilities: { total: 0, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 0 } },
        ),
      ),
    );

    expect(html).not.toContain('hatch-ambition-card__dots');
    expect(text(html)).toContain('|No capabilities yet|');
    expect(text(html)).toContain('|No change|');
  });

  it('leaves out the summary where there is none', () => {
    expect(cards(report(row('HA-1', 'Pay by card', { summary: '' })))).not.toContain('hatch-ambition-card__summary');
  });
});

describe('the cards', () => {
  it('stand one for each lane, in the report’s order', () => {
    const html = cards(report(row('HA-2', 'Second'), row('HA-1', 'First')));

    expect(count(html, '<article')).toBe(2);
    expect(html.indexOf('Second')).toBeLessThan(html.indexOf('First'));
  });

  it('draw nothing for a report that is on its way, or has no ambition', () => {
    expect(cards(null)).toBe('');
    expect(cards(report())).toBe('');
  });
});
