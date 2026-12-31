import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import type { DecisionsOwed, DecisionsOwedRow, DecisionsOwedWindow, Project } from '../types';
import { DecisionsBody } from './DecisionsOwedReportPage';

const NOW = new Date('2026-12-16T12:00:00Z');

function window(over: Partial<DecisionsOwedWindow> = {}): DecisionsOwedWindow {
  return {
    asked: 5,
    answered: 3,
    lapsed: 1,
    settled: 0,
    overturned: 0,
    medianWaitSeconds: 3 * 3600,
    p90WaitSeconds: 86400,
    answeredBy: [
      { name: 'Ada', kind: 'person', count: 2 },
      { name: 'MR-Red', kind: 'key', count: 1 },
    ],
    approved: 2,
    approvedBy: [{ name: 'Hatch', kind: 'board', count: 2 }],
    reasons: [
      { reason: 'user-sees', count: 1 },
      { reason: 'money', count: 2 },
      { reason: 'privacy-law', count: 0 },
      { reason: 'hard-to-undo', count: 0 },
      { reason: 'person-only', count: 1 },
      { reason: null, count: 1 },
    ],
    ...over,
  };
}

function steps(n: number) {
  return Array.from({ length: n }, (_, i) => ({
    start: new Date(NOW.getTime() - (n - i) * 86400_000).toISOString(),
    end: new Date(NOW.getTime() - (n - i - 1) * 86400_000).toISOString(),
    questions: i % 3,
    pullRequests: i % 2,
    oldestWaitSeconds: i % 3 === 0 && i % 2 === 0 ? null : 3600,
  }));
}

function row(key: string | null, limit: number | null, w = window()): DecisionsOwedRow {
  return { projectId: key === null ? null : key.length, key, limit, steps: steps(7), window: w };
}

function answer(over: Partial<DecisionsOwed> = {}): DecisionsOwed {
  return {
    from: '2026-12-09T12:00:00Z',
    to: '2026-12-16T12:00:00Z',
    stepMinutes: 1440,
    projects: [row('HA', 4)],
    board: row(null, null),
    ...over,
  };
}

const project = (key: string): Project => ({ id: key.length, key, name: key }) as unknown as Project;

function render(a: DecisionsOwed | null): string {
  return renderToStaticMarkup(
    <MemoryRouter>
      <DecisionsBody answer={a} projects={[project('HA'), project('WEB')]} now={NOW} />
    </MemoryRouter>,
  );
}

describe('DecisionsBody', () => {
  it('says so, and draws nothing, when no project is chosen', () => {
    const html = render(null);

    expect(html).not.toContain('<table');
    expect(html).not.toContain('<svg');
  });

  it('draws a title-carrying slot per step and a text alternative', () => {
    const html = render(answer());

    expect(html.match(/hatch-decisions-slot/g)).toHaveLength(7);
    expect(html).toContain('role="img"');
    expect(html).toContain('waiting, oldest waited 1 hour');
  });

  it('draws the limit line and its number for exactly one project with a limit', () => {
    const html = render(answer());

    expect(html).toContain('hatch-decisions-limit-line');
    expect(html).toContain('Limit 4');
  });

  it('draws no limit line for one project without a limit', () => {
    const html = render(answer({ projects: [row('HA', null)] }));

    expect(html).not.toContain('hatch-decisions-limit-line');
    expect(html).not.toContain('Limit ');
  });

  it('draws no limit line for several projects, whatever their limits', () => {
    const html = render(answer({ projects: [row('HA', 4), row('WEB', 2)] }));

    expect(html).not.toContain('hatch-decisions-limit-line');
    expect(html).not.toContain('Limit ');
  });

  it('draws a row per project and one for the board, with waits in words', () => {
    const html = render(answer({ projects: [row('HA', 4), row('WEB', 2)] }));

    expect(html).toContain('>HA<');
    expect(html).toContain('>WEB<');
    expect(html).toContain('>Board<');
    expect(html).toContain('3 hours');
    expect(html).toContain('1 day');
  });

  it('shows Settled and Overturned after Lapsed, with a line saying what they are', () => {
    const html = render(answer({ board: row(null, null, window({ lapsed: 4, settled: 13, overturned: 6 })) }));

    expect(html).toMatch(/>Lapsed<\/th><th[^>]*>Settled<\/th><th[^>]*>Overturned<\/th>/);
    expect(html).toMatch(/>4<\/td><td[^>]*>13<\/td><td[^>]*>6<\/td>/);
    expect(html).toContain('Settled: the board let the question go ahead');
    expect(html).toContain('Overturned: how many of those');
  });

  it('reads a wait with nothing behind it as none, never 0', () => {
    const html = render(
      answer({
        projects: [row('HA', null, window({ answered: 0, medianWaitSeconds: null, p90WaitSeconds: null }))],
        board: row(null, null, window({ answered: 0, medianWaitSeconds: null, p90WaitSeconds: null })),
      }),
    );

    expect(html).toContain('>none<');
    expect(html).not.toContain('0 minutes');
  });

  it('names who answered and who approved, each marked by kind', () => {
    const html = render(answer());

    expect(html).toContain('Ada');
    expect(html).toContain('>person<');
    expect(html).toContain('MR-Red');
    expect(html).toContain('>key<');
    expect(html).toContain('Hatch');
    expect(html).toContain('>board<');
  });

  it('says none for an empty actor list, and says the limit is today\u2019s setting', () => {
    const html = render(answer({ board: row(null, null, window({ answeredBy: [], approvedBy: [] })) }));

    expect(html).toContain('none');
    expect(html).toContain('setting today');
  });

  it('counts the questions by reason, a column for each and one for none, adding up to Asked', () => {
    const sevens = [
      { reason: 'user-sees' as const, count: 7 },
      { reason: 'money' as const, count: 6 },
      { reason: 'privacy-law' as const, count: 5 },
      { reason: 'hard-to-undo' as const, count: 4 },
      { reason: 'person-only' as const, count: 3 },
      { reason: null, count: 2 },
    ];
    const html = render(
      answer({
        projects: [row('HA', null)],
        board: row(null, null, window({ asked: 27, reasons: sevens })),
      }),
    );

    const heads = ['Project', 'A user sees it', 'Costs money', 'Privacy or law', 'Hard to undo', 'Only a person', 'No reason given'];
    expect(html).toContain('Why they were asked');
    expect(html).toContain(heads.map((h) => `${h}</th>`).join('<th scope="col">'));

    /* The project row is the fixture's 1, 2, 0, 0, 1, 1: five asked. */
    expect(html).toContain('>1</td><td class="hatch-decisions-cell">2</td><td class="hatch-decisions-cell">0</td>');

    expect(html).toContain(sevens.map((r) => `<td class="hatch-decisions-cell">${r.count}</td>`).join(''));
    expect(sevens.reduce((sum, r) => sum + r.count, 0)).toBe(27);
  });

  it('shows a reason the read leaves out as 0, never blank', () => {
    const html = render(answer({ board: row(null, null, window({ reasons: [] })) }));

    expect(html).toContain('Why they were asked');
    expect(html).not.toMatch(/<td class="hatch-decisions-cell"><\/td>/);
  });
});
