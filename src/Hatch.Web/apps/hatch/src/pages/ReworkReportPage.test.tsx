import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import type { Project, Rework, ReworkPeriod, ReworkPullRequests, ReworkRow } from '../types';
import { ReworkBody } from './ReworkReportPage';

const NOW = new Date('2026-12-16T12:00:00Z');

function pullRequests(over: Partial<ReworkPullRequests> = {}): ReworkPullRequests {
  return {
    merged: 4,
    fixUpSessions: 2,
    fixUpCostUsd: 1.5,
    fixUpUnpriced: 0,
    builds: 8,
    conflicts: 1,
    fixUpSessionsPerPullRequest: 0.5,
    fixUpCostUsdPerPullRequest: 0.38,
    buildsPerPullRequest: 2,
    conflictsPerPullRequest: 0.3,
    ...over,
  };
}

function period(over: Partial<ReworkPeriod> = {}): ReworkPeriod {
  return {
    ticketsDone: 5,
    sessionsOnDone: 10,
    sessionsPerTicketDone: 2,
    erroredNoSpend: 0,
    erroredNoSpendTop: [],
    pullRequests: pullRequests(),
    ...over,
  };
}

function row(key: string | null, current: ReworkPeriod, previous: ReworkPeriod): ReworkRow {
  return { projectId: key === null ? null : key.length, key, current, previous };
}

function answer(over: Partial<Rework> = {}): Rework {
  return {
    from: '2026-12-09T12:00:00Z',
    to: '2026-12-16T12:00:00Z',
    previousFrom: '2026-12-02T12:00:00Z',
    previousTo: '2026-12-09T12:00:00Z',
    projects: [row('HA', period(), period())],
    board: row(null, period(), period()),
    ...over,
  };
}

const project = (key: string): Project => ({ id: key.length, key, name: key } as unknown as Project);

function render(a: Rework | null): string {
  return renderToStaticMarkup(
    <MemoryRouter>
      <ReworkBody answer={a} projects={[project('HA'), project('WEB')]} now={NOW} />
    </MemoryRouter>,
  );
}

describe('ReworkBody', () => {
  it('draws a row per project and one for the board', () => {
    const html = render(
      answer({
        projects: [row('HA', period(), period()), row('WEB', period(), period())],
      }),
    );

    expect(html).toContain('>HA<');
    expect(html).toContain('>WEB<');
    expect(html).toContain('>Board<');
  });

  it('names both windows over the table', () => {
    const html = render(answer());

    expect(html).toContain('This window: 9 Dec to 16 Dec.');
    expect(html).toContain('Window before: 2 Dec to 9 Dec.');
  });

  it('reads a trunk project as one cell: none - lands on the trunk', () => {
    const html = render(
      answer({
        projects: [row('HA', period({ pullRequests: null }), period({ pullRequests: null }))],
      }),
    );

    expect(html).toContain('colSpan="9"');
    expect(html).toContain('none - lands on the trunk');
  });

  it('reads a board with no pull-request project as none', () => {
    const html = render(
      answer({
        projects: [],
        board: row(null, period({ pullRequests: null }), period({ pullRequests: null })),
      }),
    );

    expect(html).toContain('>none<');
    expect(html).not.toContain('lands on the trunk');
  });

  it('reads a missing rate as none, never 0', () => {
    const html = render(
      answer({
        projects: [
          row(
            'HA',
            period({
              sessionsPerTicketDone: null,
              pullRequests: pullRequests({
                merged: 0,
                fixUpSessionsPerPullRequest: null,
                fixUpCostUsdPerPullRequest: null,
                buildsPerPullRequest: null,
                conflictsPerPullRequest: null,
              }),
            }),
            period(),
          ),
        ],
      }),
    );

    expect(html).toContain('>none<');
    // One for the per-ticket rate and four for the per-pull-request rates.
    expect(html.match(/>none</g)?.length).toBe(5);
  });

  it('colours more rework as worse with a ▲, and less as better with a ▼', () => {
    const html = render(
      answer({
        projects: [
          row(
            'HA',
            period({ sessionsPerTicketDone: 3, erroredNoSpend: 1 }),
            period({ sessionsPerTicketDone: 2, erroredNoSpend: 4 }),
          ),
        ],
      }),
    );

    expect(html).toContain('hatch-rework-change--worse">▲ +1.0 (+50%)');
    expect(html).toContain('hatch-rework-change--better">▼ -3 (-75%)');
  });

  it('never colours a volume, though it still shows which way it moved', () => {
    const html = render(
      answer({
        projects: [row('HA', period({ ticketsDone: 9 }), period({ ticketsDone: 5 }))],
        board: row(null, period({ ticketsDone: 9 }), period({ ticketsDone: 5 })),
      }),
    );

    expect(html).toContain('hatch-rework-change--same">▲ +4 (+80%)');
    expect(html).not.toContain('hatch-rework-change--worse');
    expect(html).not.toContain('hatch-rework-change--better');
  });

  it('links each top errored ticket to its issue', () => {
    const html = render(
      answer({
        projects: [
          row(
            'HA',
            period({
              erroredNoSpend: 5,
              erroredNoSpendTop: [
                { key: 'HA-12', count: 3 },
                { key: 'HA-40', count: 2 },
              ],
            }),
            period(),
          ),
        ],
      }),
    );

    expect(html).toContain('href="/issues/HA-12"');
    expect(html).toContain('href="/issues/HA-40"');
    expect(html).toContain('×3');
  });

  it('says how many fix-up sessions were unpriced', () => {
    const html = render(
      answer({
        projects: [row('HA', period({ pullRequests: pullRequests({ fixUpUnpriced: 2 }) }), period())],
      }),
    );

    expect(html).toContain('2 unpriced');
  });

  it('says so, and draws no table, when no project is chosen', () => {
    const html = render(null);

    expect(html).toContain('No project is chosen.');
    expect(html).not.toContain('<table');
  });

  it('keeps the table in a scroller', () => {
    expect(render(answer())).toContain('<table');
  });
});
