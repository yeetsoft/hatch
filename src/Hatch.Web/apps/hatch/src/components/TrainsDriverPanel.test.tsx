import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { TrainsDriverPanel } from './TrainsDriverPanel';
import type { Train, TrainElection, TrainRestart, TrainRunner, TrainTest, TrainWatch } from '../types';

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

const trainOf = (el: TrainElection, driverName: string | null = 'Britta'): Train => ({
  project: 'OPS',
  lamp: 'standing',
  next: 'Next.',
  landsOnTrunk: false,
  approvedCount: 0,
  trunks: [],
  driver: { name: driverName, lastHeardAt: ago(20), lastAct: null, nextInLine: null, lastWords: null },
  approved: [],
  review: [],
  reviewCount: 0,
  boards: [],
  election: el,
});

function draw(
  props: Partial<{ election: TrainElection; tests: TrainTest[]; driverName: string | null; id: string }> = {},
) {
  const { election: el = election(), driverName = 'Britta', ...rest } = props;
  return renderToStaticMarkup(
    <TrainsDriverPanel train={trainOf(el, driverName)} tests={TESTS} readAt={READ_AT} bounds={bounds} project="OPS" driverName={driverName} {...rest} />,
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

/* The presses: what a person may do on a standing train, and what came of it. */
const RESTART: TrainRestart = { sequence: 1, by: 'Dana', at: ago(6), heard: [], driverSilent: false, next: null };
const text = (html: string) => html.replace(/<[^>]+>/g, ' ').replace(/&#x27;/g, "'").replace(/\s+/g, ' ');

describe('TrainsDriverPanel presses', () => {
  it('ends with What you can do: the three presses, each a button', () => {
    const html = draw();
    expect(html).toContain('What you can do');
    expect(html).toContain('Restart the train</h5>');
    expect(html).toContain('Set Britta aside</h5>');
    expect(html).toContain('Choose the driver</h5>');
    expect(html.indexOf('What you can do')).toBeGreaterThan(html.indexOf("The board&#x27;s own watch"));
    expect(html).toContain('Restart the train</button>');
    expect(html).toContain('Set Britta aside</button>');
  });

  it('says in red, before the press, where setting the driver aside would leave nobody', () => {
    const quiet = draw();
    expect(quiet).not.toContain('Nobody else can drive this project right now');
    const loud = draw({ election: election({ runners: RUNNERS.map((r) => (r.drives ? { ...r, leavesNone: true } : r)) }) });
    expect(loud).toContain('<strong class="hatch-trains-do-warn">Nobody else can drive this project right now, so its train would stand with no driver.</strong>');
  });

  it('greys Choose and names the one runner able, where only one is', () => {
    const html = draw({ election: election({ runners: RUNNERS.map((r) => (r.drives ? { ...r, checks: [P, P, P, P, P, P, P] } : r)) }) });
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Britta is the only one able<\/button>/);
  });

  it('lists every runner to choose from, greyed with its own reason where one fails a test', () => {
    const able = RUNNERS.map((r) => (r.name === 'Britta' || r.name === 'Jeff' ? { ...r, checks: [P, P, P, P, P, P, P] } : r));
    const html = draw({ election: election({ runners: able }) });
    expect(html).toContain('>Choose the driver</button>');
    expect(html).not.toContain('is the only one able');
  });

  it('shows who chose a runner, and offers to clear it', () => {
    const chosen = { runner: 'Jeff', by: 'Dana', at: ago(120), drives: true, failedTest: null, result: '', instead: null };
    const html = draw({ election: election({ chosen, runners: RUNNERS.map((r) => (r.name === 'Jeff' ? { ...r, chosen: true } : r)) }) });
    expect(text(html)).toContain('Jeff was chosen by Dana, 2 minutes ago.');
    expect(html).toContain('Clear the choice</button>');
    expect(html).toContain('Chosen</span>');
  });

  it('shows who set a runner aside and when, with Put back beside it, and Set aside on the rest', () => {
    const html = draw({ election: election({ setAside: [{ runner: 'Troy', by: 'Dana', at: ago(180) }] }) });
    expect(text(html)).toContain('Set aside by Dana, 3 minutes ago');
    expect(html).toContain('aria-label="Put Troy back"');
    expect(html).toContain('aria-label="Set Annie aside"');
  });

  it('draws asked, while the driver has not heard it', () => {
    const html = text(draw({ election: election({ restart: RESTART, hearSeconds: 30 }) }));
    expect(html).toContain("Restart asked 6 seconds ago, by Dana. Waiting for Britta's loop to hear it, within 30 seconds.");
  });

  it('draws heard, then what the driver did next', () => {
    const heard = { ...RESTART, heard: [{ runner: 'Britta', at: ago(4) }] };
    expect(text(draw({ election: election({ restart: heard, hearSeconds: 30 }) }))).toContain('Britta restarted its train 4 seconds ago.');
    const next = { ...heard, next: { kind: 'act', text: 'Britta merged OPS-7', at: ago(2) } };
    expect(text(draw({ election: election({ restart: next, hearSeconds: 30 }) }))).toContain('Britta merged OPS-7 2 seconds ago.');
  });

  it('says a silent driver plainly', () => {
    const html = text(draw({ election: election({ restart: { ...RESTART, driverSilent: true } }) }));
    expect(html).toContain('Britta has not heard it, and the board has stopped waiting.');
  });

  it('greys all three presses for a person who may not, and says why once', () => {
    const refusal = 'Only an owner of OPS, or an admin, may change who drives its train.';
    const html = draw({ election: election({ press: { may: false, refusal } }) });
    expect(html.split(refusal)).toHaveLength(2);
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Restart the train<\/button>/);
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>Set Britta aside<\/button>/);
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*aria-describedby=/);
    expect(html).not.toContain('<button hidden');
  });

  it('says who may press, and that each press is on the head ticket\'s trail', () => {
    const html = text(draw());
    expect(html).toContain('An owner of the project, or an admin, may press these.');
    expect(html).toContain("Each press is written on the head ticket's trail, with who pressed it.");
  });

  it('draws no control that merges, approves or moves a ticket', () => {
    const html = draw();
    expect(html).not.toMatch(/>(Merge|Approve|Move)[^<]*<\/button>/i);
  });
});
