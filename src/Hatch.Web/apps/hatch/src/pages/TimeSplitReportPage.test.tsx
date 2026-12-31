import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it } from 'vitest';
import { REASON_PATTERN } from '../components/TimeSplitChart';
import { REASONS } from '../lib/timeSplit';
import { withMeasure, withTicket, withType } from '../lib/timeSplit';
import { resolveCategory, withCategory } from '../lib/reportCategory';
import { noProjectWords, withProjects } from '../lib/timeline';
import { withWindow } from '../lib/reportWindow';
import type { Project, TimeSplit, TimeSplitRow, TimeSplitTicket } from '../types';
import { TimeSplitBody } from './TimeSplitReportPage';

const NOW = new Date('2026-12-16T12:00:00Z');

const project = (id: number, key: string): Project => ({ id, key, name: key, color: '#336699' }) as unknown as Project;

function row(projectId: number | null, key: string | null, tickets: number): TimeSplitRow {
  return {
    projectId,
    key,
    tickets,
    reasons: REASONS.map((reason, i) => ({
      reason,
      totalHours: tickets === 0 ? 0 : 10 - i,
      share: tickets === 0 ? 0 : i === 0 ? 0.6 : i === 1 ? 0.4 : 0,
      medianHours: tickets === 0 ? null : 2 - i * 0.1,
    })),
  };
}

const ticket = (key: string, hours: number): TimeSplitTicket => ({
  key,
  title: `Title of ${key}`,
  spanStart: '2026-12-10T00:00:00Z',
  spanEnd: new Date(Date.parse('2026-12-10T00:00:00Z') + hours * 3_600_000).toISOString(),
  seconds: { agent: hours * 1800, person: hours * 1800 },
});

function answer(over: Partial<TimeSplit> = {}): TimeSplit {
  return {
    from: '2026-12-09T12:00:00Z',
    to: '2026-12-16T12:00:00Z',
    projects: [row(1, 'AA', 2), row(2, 'BB', 0)],
    board: row(null, null, 2),
    tickets: [ticket('AA-1', 2), ticket('AA-2', 30)],
    ...over,
  };
}

function render(a: TimeSplit | null, over: { measure?: 'share' | 'median'; ticket?: string | null } = {}): string {
  return renderToStaticMarkup(
    <MemoryRouter>
      <TimeSplitBody
        answer={a}
        projects={[project(1, 'AA'), project(2, 'BB')]}
        measure={over.measure ?? 'share'}
        ticket={over.ticket ?? null}
        now={NOW}
        onTicket={() => {}}
      />
    </MemoryRouter>,
  );
}

const bars = (html: string): number => (html.match(/<svg class="hatch-time-split-svg"/g) ?? []).length;

describe('TimeSplitBody', () => {
  it('says no project is chosen, and draws nothing', () => {
    const html = render(null);

    expect(html).toContain(noProjectWords());
    expect(html).not.toContain('<svg');
  });

  it('says so, and draws nothing, when no ticket finished', () => {
    const html = render(answer({ board: row(null, null, 0), tickets: [] }));

    expect(html).toContain('No ticket finished in this window.');
    expect(html).not.toContain('<svg');
  });

  it('draws a bar for each project that has tickets, and one for the board', () => {
    const html = render(answer());

    expect(bars(html)).toBe(2);
    expect(html).toContain('No tickets');
    expect(html).toContain('Board');
  });

  it('names the window', () => {
    expect(render(answer())).toContain('9 Dec to 16 Dec');
  });

  it('lays each bar’s segments across exactly its width', () => {
    const html = render(answer());
    const first = html.slice(html.indexOf('<svg class="hatch-time-split-svg"'));
    const svg = first.slice(0, first.indexOf('</svg>'));
    const widths = [...svg.matchAll(/<rect class="hatch-time-split-seg [^"]*" x="[^"]*" y="0" width="([\d.]+)"/g)].map((m) =>
      Number(m[1]),
    );

    expect(widths).toHaveLength(2);
    expect(widths.reduce((sum, w) => sum + w, 0)).toBeCloseTo(600, 5);
  });

  it('adds one bar for a chosen ticket, and none for a key that is not in the answer', () => {
    expect(bars(render(answer(), { ticket: 'AA-2' }))).toBe(3);
    expect(bars(render(answer(), { ticket: 'ZZ-9' }))).toBe(2);
  });

  it('lists tickets longest span first', () => {
    const html = render(answer());

    expect(html.indexOf('AA-2</a>')).toBeLessThan(html.indexOf('AA-1</a>'));
    expect(html).toContain('href="/issues/AA-2"');
  });

  it('marks the chosen ticket’s button pressed', () => {
    const html = render(answer(), { ticket: 'AA-1' });

    expect(html.match(/aria-pressed="true"/g)).toHaveLength(1);
    expect(html.match(/aria-pressed="false"/g)).toHaveLength(1);
  });

  it('says medians do not add up, in median mode only', () => {
    expect(render(answer(), { measure: 'median' })).toContain('Medians do not add up to one ticket.');
    expect(render(answer())).not.toContain('Medians do not add up');
  });

  it('draws the legend in reason order', () => {
    const html = render(answer());

    expect(html.indexOf('An agent working')).toBeLessThan(html.indexOf('Waiting for a runner'));
  });
});

describe('REASON_PATTERN', () => {
  it('gives each of the seven reasons its own pattern', () => {
    expect(Object.keys(REASON_PATTERN)).toHaveLength(7);
    expect(new Set(Object.values(REASON_PATTERN)).size).toBe(7);
  });
});

describe('the address', () => {
  it('keeps every choice when they are written one after another', () => {
    let params = new URLSearchParams();
    params = withWindow(params, { from: '2026-12-01T00:00:00.000Z', to: '2026-12-08T00:00:00.000Z' });
    params = withProjects(params, ['AA'], ['AA', 'BB']);
    params = withType(params, 'story');
    params = withCategory(params, 'bug');
    params = withMeasure(params, 'median');
    params = withTicket(params, 'AA-2');

    expect(params.get('from')).toBe('2026-12-01T00:00:00.000Z');
    expect(params.getAll('project')).toEqual(['AA']);
    expect(params.get('type')).toBe('story');
    expect(params.get('category')).toBe('bug');
    expect(resolveCategory(params)).toBe('bug');
    expect(params.get('measure')).toBe('median');
    expect(params.get('ticket')).toBe('AA-2');
  });
});
