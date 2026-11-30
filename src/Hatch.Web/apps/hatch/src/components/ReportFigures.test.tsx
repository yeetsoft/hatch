import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { AmbitionReportBody } from './AmbitionReport';
import { ReportFigures } from './ReportFigures';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionReport, AmbitionReportTotals, Project } from '../types';

/* No DOM runner: the figures are rendered from props, so what each state and
   each reader says is checked as text. What the colours and the columns look
   like is the driver case's. */

const NOW = new Date(2026, 10, 29, 12, 0);

const totals = (over: Partial<AmbitionReportTotals> = {}): AmbitionReportTotals => ({
  capabilities: { total: 52, holds: 21, inFlight: 8, waitsOnPerson: 2, notStarted: 21 },
  deliveredInPeriod: 11,
  openEpics: 5,
  shippedEpics: 4,
  shippedStories: 17,
  next: { key: 'HA-12', title: 'Pay by card', at: new Date(2027, 0, 30, 15, 0).toISOString() },
  spentUsd: 412.5,
  budgetUsd: 900,
  withoutBudget: 0,
  unpricedSessions: 0,
  ...over,
});

const SUMMARY = {
  client: '1 ambition is running. 21 of 52 capabilities are delivered, 11 of them in these two weeks. Pay by card is likely to finish next, by 30 January.',
  team: '1 ambition is running. 21 of 52 capabilities hold, 11 of them in these two weeks. Pay by card (HA-12) is likely to finish next, by 30 January.',
};

const report = (over: Partial<AmbitionReportTotals> = {}, rows = 1): AmbitionReport => ({
  to: NOW.toISOString(),
  readAt: NOW.toISOString(),
  /* The figures only count the rows; the sheet's lanes under them read each
     one, and the cards under those, so a row holds the least a lane and a card
     are drawn from. */
  ambitions: Array.from(
    { length: rows },
    (_, i) =>
      ({
        progress: {
          key: `HA-${i + 1}`,
          title: 'Pay by card',
          startedAt: null,
          deliveries: [],
          period: { delivered: [], epics: [], stories: [] },
          now: { likely: null, reason: 'too-early', needs: 3 },
          atStart: { likely: null },
          moved: null,
          openEpics: [],
          capabilities: [],
          summary: '',
        },
        finishedOn: null,
        budget: { budgetUsd: null, spentUsd: 0, unpricedSessions: 0, spent: false },
        reason: null,
        capabilities: { total: 1, holds: 0, inFlight: 0, waitsOnPerson: 0, notStarted: 1 },
      }) as unknown as AmbitionReport['ambitions'][number],
  ),
  totals: totals(over),
  comingUp: [],
  summary: rows === 0 ? null : SUMMARY,
});

const figures = (
  read: AmbitionReport | null,
  reader: Reader = 'client',
  error: string | null = null,
  words = 'in these two weeks',
) => renderToStaticMarkup(<ReportFigures report={read} error={error} reader={reader} words={words} now={NOW} />);

const text = (html: string) => html.replace(/<[^>]*>/g, '|').replace(/\|+/g, '|');

describe('the figures for the client', () => {
  const html = figures(report());

  it('draws four cells and no fifth', () => {
    expect(html.match(/<section class="hatch-ambition-report-cell/g)).toHaveLength(4);
    expect(html).not.toContain('--team');
    expect(html).not.toContain('hatch-ambition-report-cell--spent');
  });

  it('reads each cell in the client’s words, in order', () => {
    const words = text(html);

    expect(words).toContain('|Capabilities delivered|21 of 52|');
    expect(words).toContain('|+11 in these two weeks|');
    expect(words).toContain('|In progress|8|across 5 open epics · 2 more waiting on a decision|');
    expect(words).toContain('|Shipped in these two weeks|4 epics|17 stories|');
    expect(words).toContain('|Likely next to finish|Pay by card|by 30 Jan 2027|');
  });

  it('names the four counts in the client’s words, zeros listed too', () => {
    const none = text(figures(report({ capabilities: { total: 3, holds: 3, inFlight: 0, waitsOnPerson: 0, notStarted: 0 } })));

    expect(none).toContain('3 delivered|0 in progress|0 waiting on a decision|0 not started');
    expect(html).toContain(
      'aria-label="21 delivered, 8 in progress, 2 waiting on a decision, 21 not started"',
    );
  });

  it('shows no money and no key', () => {
    expect(html).not.toContain('$');
    expect(html).not.toContain('HA-12');
    expect(html).not.toContain('Spent');
  });
});

describe('the figures for the team', () => {
  const html = figures(report(), 'team');

  it('draws five cells, on the grid’s Team modifier', () => {
    expect(html.match(/<section class="hatch-ambition-report-cell/g)).toHaveLength(5);
    expect(html).toContain('hatch-ambition-report-figures hatch-ambition-report-figures--team');
    expect(html).toContain('hatch-ambition-report-cell hatch-ambition-report-cell--spent');
  });

  it('reads each cell in the board’s words, with the key beside the title', () => {
    const words = text(html);

    expect(words).toContain('|Capabilities that hold|21 of 52|');
    expect(words).toContain('|In flight|8|across 5 open epics · 2 more waiting on a person|');
    expect(words).toContain('|Likely next to finish|Pay by card| HA-12|by 30 Jan 2027|');
    expect(words).toContain('|Spent|$412.50 of $900.00|');
    expect(html).toContain('aria-label="21 hold, 8 in flight, 2 waiting on a person, 21 not started"');
  });

  it('draws the fifth cell last', () => {
    expect(html.indexOf('hatch-ambition-report-cell--spent')).toBeGreaterThan(html.indexOf('Likely next to finish'));
  });
});

describe('the spent cell', () => {
  const spent = (over: Partial<AmbitionReportTotals>) => {
    const html = figures(report(over), 'team');
    return text(html.slice(html.indexOf('hatch-ambition-report-cell--spent')));
  };

  it('reads spent alone with a line for the ambitions with no budget', () => {
    expect(spent({ withoutBudget: 1 })).toContain('|Spent|$412.50 spent|1 ambition has no budget|');
    expect(spent({ withoutBudget: 2 })).toContain('|Spent|$412.50 spent|2 ambitions have no budget|');
  });

  it('says it is a floor where a session had no price', () => {
    expect(spent({ unpricedSessions: 2 })).toContain('2 sessions carried no price, so this reads as at least that much.');
  });

  it('says nothing more with every session priced and every ambition budgeted', () => {
    expect(spent({})).not.toContain('no price');
    expect(spent({})).not.toContain('no budget');
  });
});

describe('the period', () => {
  it.each([
    ['in these four weeks', 'Shipped in these four weeks', '+11 in these four weeks'],
    ['since each ambition started', 'Shipped since each ambition started', '+11 since each ambition started'],
    ['from 2 to 15 January', 'Shipped from 2 to 15 January', '+11 from 2 to 15 January'],
    ['on 29 January', 'Shipped on 29 January', '+11 on 29 January'],
  ] as const)('says %s where the sheet is given it', (period, shipped, change) => {
    const words = text(figures(report(), 'client', null, period));

    expect(words).toContain(shipped);
    expect(words).toContain(change);
  });
});

describe('the fourth cell with no range', () => {
  it('says it is too early to say, and no date', () => {
    for (const reader of ['client', 'team'] as const) {
      const words = text(figures(report({ next: null }), reader));

      expect(words).toContain('|Likely next to finish|Too early to say|');
      expect(words).not.toContain(' by ');
      expect(words).not.toContain('HA-12');
    }
  });
});

describe('the states', () => {
  it('says Loading… while the read is on its way, and draws no cell', () => {
    const html = figures(null);

    expect(text(html)).toBe('|Loading…|');
    expect(html).not.toContain('hatch-ambition-report-cell');
  });

  it('says one sentence, and draws no cell, with no ambition to count', () => {
    for (const reader of ['client', 'team'] as const) {
      const html = figures(report({}, 0), reader);

      expect(text(html)).toBe('|No ambition is under way in this scope, and none finished in this period.|');
      expect(html).not.toContain('hatch-ambition-report-cell');
      expect(html).not.toContain('hatch-ambition-bar');
    }
  });

  it('says the figures could not be read, and why, where the read failed', () => {
    const html = figures(null, 'client', 'The server is down.');

    expect(text(html)).toBe('|The figures could not be read. The server is down.|');
    expect(html).toContain('text-danger');
    expect(html).not.toContain('hatch-ambition-report-cell');
  });
});

describe('the sheet', () => {
  const project = { id: 1, key: 'ALP', name: 'Alpha', color: null, icon: null, logoUpdatedAt: null } as Project;

  const sheet = (read: AmbitionReport | null, error: string | null, reader: Reader = 'client') =>
    renderToStaticMarkup(
      <MemoryRouter>
        <AmbitionReportBody
          projects={[project]}
          isScoped={false}
          now={NOW}
          reader={reader}
          report={read}
          reportError={error}
          onView={() => {}}
        />
      </MemoryRouter>,
    );

  it.each([
    ['figures', report(), null],
    ['no ambition', report({}, 0), null],
    ['a failure', null, 'Nope.'],
    ['loading', null, null],
  ] as const)('draws the masthead, then the figures, with %s', (_state, read, error) => {
    const html = sheet(read, error);

    expect(html).toContain('hatch-ambition-report-masthead');
    expect(html.indexOf('hatch-ambition-report-masthead')).toBeLessThan(
      html.indexOf(error ? 'text-danger' : read && read.ambitions.length > 0 ? 'hatch-ambition-report-figures' : 'text-muted'),
    );
    expect(html).toContain('29 November 2026');
  });
  it('draws the summary as one paragraph after the masthead and before the figures', () => {
    const html = sheet(report(), null);

    expect(html.match(/class="hatch-ambition-report-summary"/g)).toHaveLength(1);
    expect(html.indexOf('hatch-ambition-report-masthead')).toBeLessThan(html.indexOf('hatch-ambition-report-summary'));
    expect(html.indexOf('hatch-ambition-report-summary')).toBeLessThan(html.indexOf('hatch-ambition-report-figures'));
  });

  it('writes it for the client with no key, and for the team with the key after the title', () => {
    expect(text(sheet(report(), null, 'client'))).toContain(SUMMARY.client);
    expect(text(sheet(report(), null, 'client'))).not.toContain('(HA-12)');
    expect(text(sheet(report(), null, 'team'))).toContain(SUMMARY.team);
    expect(text(sheet(report(), null, 'team'))).not.toContain(SUMMARY.client);
  });

  it.each([
    ['no ambition', report({}, 0), null],
    ['a failure', null, 'Nope.'],
    ['loading', null, null],
  ] as const)('draws no paragraph with %s, and the figures’ own sentence stands alone', (_state, read, error) => {
    const html = sheet(read, error);

    expect(html).not.toContain('hatch-ambition-report-summary');
    expect(html.match(/hatch-ambition-report-message/g)).toHaveLength(1);
  });
});
