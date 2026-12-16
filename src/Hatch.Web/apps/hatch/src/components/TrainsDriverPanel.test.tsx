import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { TrainsDriverPanel } from './TrainsDriverPanel';
import type { TrainElection, TrainRunner, TrainTest, TrainWatch } from '../types';

/* The panel works out no state: these feed it a read and check it drew that read, in that order. */

// Wednesday 16 December 2026, 12:05 UTC.
const READ_AT = Date.parse('2026-12-16T12:05:00Z');
const ago = (seconds: number) => new Date(READ_AT - seconds * 1000).toISOString();
const bounds = { runnerGoneSeconds: 90, watchSeconds: 600, shareSeconds: 5 };

const TESTS: TrainTest[] = [
  { id: 'heard', name: 'Heard from' },
  { id: 'loop', name: 'A loop' },
  { id: 'agent', name: 'Agent up' },
  { id: 'forge', name: 'Forge works' },
  { id: 'checkout', name: 'Has a checkout' },
  { id: 'merge', name: 'May merge' },
  { id: 'passed-over', name: 'Not passed over' },
];

const P = 'passed';
const F = 'failed';
const N = 'not-reached';

const runner = (over: Partial<TrainRunner> & Pick<TrainRunner, 'name' | 'checks' | 'result'>): TrainRunner => ({
  runningSince: '2026-12-10T09:00:00Z',
  lastHeardAt: ago(20),
  drives: false,
  ...over,
});

/** The five runners of the design's picture. */
const RUNNERS: TrainRunner[] = [
  runner({
    name: 'Britta',
    runningSince: '2026-12-14T09:00:00Z',
    checks: [P, P, P, P, P, P, F],
    drives: true,
    result: 'Passed over at 12:11 UTC. Nobody else can drive, so the board handed the train back.',
  }),
  runner({ name: 'Jeff', runningSince: '2026-12-15T09:00:00Z', checks: [P, P, P, P, P, F, N], result: 'Cannot drive. Its key belongs to nobody who owns or approves OPS.' }),
  runner({ name: 'Annie', runningSince: '2026-12-15T10:00:00Z', checks: [P, P, P, P, F, N, N], result: "Cannot drive. It holds no checkout of OPS's repository." }),
  runner({ name: 'Abed', runningSince: '2026-12-16T09:00:00Z', checks: [P, P, P, F, N, N, N], result: 'Cannot drive. Its forge sign-in fails.' }),
  runner({ name: 'Troy', runningSince: null, lastHeardAt: ago(240), checks: [F, N, N, N, N, N, N], result: 'Cannot drive. Not heard from in 90 seconds.' }),
];

const WATCH: TrainWatch = {
  watching: true,
  sentence: "OPS's train has watched OPS-7 since 12:01 UTC, after passing Britta over at 12:11 UTC.",
  headKey: 'OPS-7',
  readySince: '2026-12-16T12:01:00Z',
  lastPassedOver: 'Britta',
  lastPassedOverAt: '2026-12-16T12:11:00Z',
  nextPassOverAt: '2026-12-16T12:11:00Z',
  passOvers: 1,
  boundSeconds: 600,
};

const election = (over: Partial<TrainElection> = {}): TrainElection => ({
  runners: RUNNERS,
  watch: WATCH,
  press: { may: true, refusal: null },
  ...over,
});

function draw(
  props: Partial<{ election: TrainElection; tests: TrainTest[]; driverName: string | null; id: string }> = {},
) {
  return renderToStaticMarkup(
    <TrainsDriverPanel election={election()} tests={TESTS} readAt={READ_AT} bounds={bounds} project="OPS" driverName="Britta" {...props} />,
  );
}

const rowOf = (html: string, name: string) => {
  const start = html.indexOf(`<tr`, html.indexOf(`>${name}</div>`) - 200);
  return html.slice(start, html.indexOf('</tr>', start));
};

describe('TrainsDriverPanel', () => {
  it('is headed with the project and who drives', () => {
    expect(draw()).toContain('Who may drive OPS, and why Britta does');
  });

  it('says nobody drives where nobody can', () => {
    const html = draw({ driverName: null, election: election({ runners: RUNNERS.map((r) => ({ ...r, drives: false })) }) });
    expect(html).toContain('Who may drive OPS, and why nobody does');
  });

  it('draws one row for each runner, in the read\'s order, each named at the head of its row', () => {
    const html = draw();
    const names = [...html.matchAll(/<th scope="row"[^>]*><div class="hatch-trains-elect-name">([^<]+)<[/]/g)].map((m) => m[1]);
    expect(names).toEqual(['Britta', 'Jeff', 'Annie', 'Abed', 'Troy']);
  });

  it('draws one column for each test in the read, in its order, under its own name', () => {
    const html = draw();
    const heads = [...html.matchAll(/<th scope="col"[^>]*>([^<]+)<[/]/g)].map((m) => m[1]);
    expect(heads).toEqual(['Runner', ...TESTS.map((t) => t.name), 'So']);
  });

  it('draws a column for a test a later release adds, with no change here', () => {
    const tests = [...TESTS.slice(0, 6), { id: 'quota', name: 'Under quota' }, TESTS[6]];
    const runners = RUNNERS.map((r) => ({ ...r, checks: [...r.checks.slice(0, 6), N, r.checks[6]] }));
    const html = draw({ tests, election: election({ runners }) });
    expect(html).toContain('>Under quota<');
    expect(html.match(/<td class="hatch-trains-elect-cell"/g)).toHaveLength(5 * 8);
  });

  it('tells a screen reader each cell in words, and hides the mark from it', () => {
    const britta = rowOf(draw(), 'Britta');
    expect(britta.match(/<span class="hatch-visually-hidden">passed<\/span>/g)).toHaveLength(6);
    expect(britta.match(/<span class="hatch-visually-hidden">failed<\/span>/g)).toHaveLength(1);
    expect(britta).toContain('<span class="hatch-trains-check hatch-trains-check--success" aria-hidden="true">✓</span>');
    expect(britta).toContain('<span class="hatch-trains-check hatch-trains-check--danger" aria-hidden="true">✗</span>');
    const troy = rowOf(draw(), 'Troy');
    expect(troy.match(/<span class="hatch-visually-hidden">not reached<\/span>/g)).toHaveLength(6);
    expect(troy).toContain('aria-hidden="true">–</span>');
  });

  it('draws a dash for a check the read left short, rather than throwing', () => {
    const html = draw({ election: election({ runners: [{ ...RUNNERS[0], checks: [P] }] }) });
    expect(html.match(/<span class="hatch-visually-hidden">not reached<\/span>/g)).toHaveLength(6);
  });

  it('says since when each runner has run, or when one not heard from lately was last heard', () => {
    const html = draw();
    expect(rowOf(html, 'Britta')).toContain('running since Monday');
    expect(rowOf(html, 'Jeff')).toContain('running since Tuesday');
    expect(rowOf(html, 'Abed')).toContain('running since today');
    expect(rowOf(html, 'Troy')).toContain('heard from 4 minutes ago');
  });

  it('marks the driver\'s row, and only that one', () => {
    const html = draw();
    expect(html.match(/>Driver<\/span>/g)).toHaveLength(1);
    expect(rowOf(html, 'Britta')).toContain('>Driver<');
    expect(rowOf(html, 'Britta')).toContain('hatch-trains-elect-drives');
    expect(rowOf(html, 'Jeff')).not.toContain('>Driver<');
  });

  it('draws each result in the read\'s own words', () => {
    const html = draw();
    for (const r of RUNNERS) expect(html).toContain(r.result.replace(/'/g, '&#x27;'));
  });

  it('says how the winner is picked, once, under the table', () => {
    const html = draw();
    const rule = 'Of the runners with every tick, the one running longest drives. The tests are asked left to right and stop at the first that fails.';
    expect(html.split(rule)).toHaveLength(2);
    expect(html.indexOf(rule)).toBeGreaterThan(html.indexOf('</table>'));
  });

  it('captions the table and scopes its headers', () => {
    const html = draw();
    expect(html).toContain('<caption class="hatch-visually-hidden">');
    expect(html.match(/<th scope="row"/g)).toHaveLength(5);
  });

  it('says the board\'s own watch, and when it passes the driver over again, with a meter that reads 4 of 10 minutes', () => {
    const html = draw({ election: election({ watch: { ...WATCH, nextPassOverAt: '2026-12-16T12:11:00Z' } }) });
    expect(html).toContain("The board&#x27;s own watch");
    expect(html).toContain('after passing Britta over at 12:11 UTC. It passes the driver over again at 12:11 UTC.');
    expect(html).toContain('role="progressbar"');
    expect(html).toContain('aria-valuemin="0"');
    expect(html).toContain('aria-valuenow="240"');
    expect(html).toContain('aria-valuemax="600"');
    expect(html).toContain('aria-valuetext="4 of 10 minutes"');
    expect(html).toContain('>4 of 10 minutes<');
    expect(html).toContain('style="width:40%"');
  });

  it('draws no meter where the board watches no head, and says so in the read\'s own sentence', () => {
    const watch: TrainWatch = {
      watching: false,
      sentence: 'The board is not watching a head on OPS.',
      headKey: null,
      readySince: null,
      lastPassedOver: null,
      lastPassedOverAt: null,
      nextPassOverAt: null,
      passOvers: 0,
      boundSeconds: 600,
    };
    const html = draw({ election: election({ watch }) });
    expect(html).toContain('The board is not watching a head on OPS.');
    expect(html).not.toContain('progressbar');
  });

  it('draws a project nobody can drive, every row saying why', () => {
    const stuck = RUNNERS.slice(1).map((r) => ({ ...r, drives: false }));
    const html = draw({ driverName: null, election: election({ runners: stuck }) });
    expect(html.match(/<th scope="row"/g)).toHaveLength(4);
    expect(html.match(/Cannot drive\./g)).toHaveLength(4);
    expect(html).not.toContain('>Driver<');
  });

  it('carries the id the Driver button controls', () => {
    expect(draw({ id: 'panel-1' })).toContain('id="panel-1"');
  });
});
