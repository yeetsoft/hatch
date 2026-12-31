import { describe, expect, it } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { TrainsModal } from './TrainsModal';
import type { Project, Train, TrainDriver, TrainRow, TrainTrunk, TrainsRead } from '../types';

/* The dialog works out nothing: these feed it a read and check it drew that read, in that order. */

const READ_AT = Date.parse('2026-12-16T12:00:00Z');
const ago = (seconds: number) => new Date(READ_AT - seconds * 1000).toISOString();

const trunk = (over: Partial<TrainTrunk> = {}): TrainTrunk => ({
  repository: 'forge/ops',
  trunk: 'main',
  build: 'passes',
  sha: '8c21d0e9aa11',
  failing: [],
  fixKey: null,
  arrival: { key: 'OPS-3', mergedBy: 'Britta', at: ago(2 * 3600) },
  ...over,
});

const driver = (over: Partial<TrainDriver> = {}): TrainDriver => ({
  name: 'Jeff',
  lastHeardAt: ago(8),
  lastAct: { runner: 'Jeff', act: 'brought-current', issueKey: 'AER-12', at: ago(120), elected: true, offElectionSince: null },
  nextInLine: 'Annie',
  lastWords: null,
  ...over,
});

const train = (project: string, over: Partial<Train> = {}): Train => ({
  project,
  lamp: 'waiting',
  next: `Sentence for ${project}.`,
  landsOnTrunk: false,
  approvedCount: 2,
  trunks: [trunk()],
  driver: driver(),
  approved: [],
  review: [],
  reviewCount: 1,
  boards: [],
  election: {
    runners: [],
    watch: { watching: false, sentence: '', headKey: null, readySince: null, lastPassedOver: null, lastPassedOverAt: null, nextPassOverAt: null, passOvers: 0, boundSeconds: 600 },
    press: { may: true, refusal: null },
  },
  ...over,
});

const row = (key: string, over: Partial<TrainRow> = {}): TrainRow => ({
  place: null,
  key,
  title: `Title of ${key}`,
  type: 'story',
  priority: 'normal',
  priorityFrom: null,
  tags: [],
  pullRequestUrl: null,
  state: 'ready',
  sentence: `Sentence of ${key}.`,
  next: [{ kind: 'driver', words: 'Jeff' }],
  why: null,
  steps: null,
  questions: null,
  events: null,
  ...over,
});

const read = (trains: Train[], shareSeconds = 5): TrainsRead => ({
  trains,
  bounds: { runnerGoneSeconds: 90, watchSeconds: 600, shareSeconds },
  tests: [],
});

const project = (key: string, name: string, color: string | null = '#0a97a8'): Project =>
  ({ id: 1, key, name, color, icon: null, logoUpdatedAt: null }) as Project;

const projects = new Map([
  ['OPS', project('OPS', 'Operations', '#5b34d6')],
  ['AER', project('AER', 'Aerie')],
  ['WEB', project('WEB', 'Website')],
  ['DOC', project('DOC', 'Docs')],
  ['API', project('API', 'Interface')],
]);

function draw(over: Partial<Parameters<typeof TrainsModal>[0]> = {}) {
  return renderToStaticMarkup(
    <MemoryRouter>
      <TrainsModal
        open
        onClose={() => {}}
        read={read([])}
        readAt={READ_AT}
        failedAt={null}
        error={null}
        everySeconds={5}
        onRetry={() => {}}
        projects={projects}
        cards={[]}
        onTake={() => {}}
        now={READ_AT + 3000}
        {...over}
      />
    </MemoryRouter>,
  );
}

const at = (html: string, needle: string) => {
  const i = html.indexOf(needle);
  expect(i, `${needle} should be drawn`).toBeGreaterThan(-1);
  return i;
};

describe('TrainsModal', () => {
  it('gives each line a Driver button that says it is closed, and draws no panel until it is pressed', () => {
    const html = draw({ read: read([train('OPS'), train('AER')]) });
    expect(html.match(/<button[^>]*aria-expanded="false"[^>]*>Driver<\/button>/g)).toHaveLength(2);
    expect(html).not.toContain('hatch-trains-panel');
    expect(html).not.toContain('Who may drive');
  });

  it('is titled Merge trains, wide, and draws nothing while closed', () => {
    const html = draw({ read: read([train('OPS')]) });
    expect(html).toContain('Merge trains');
    expect(html).toContain('hatch-modal__panel--wide');
    expect(draw({ open: false })).toBe('');
  });

  it('draws the lines in the read\'s order, whatever the lamps', () => {
    const html = draw({
      read: read([
        train('WEB', { lamp: 'moving' }),
        train('OPS', { lamp: 'standing' }),
        train('AER', { lamp: 'waiting' }),
      ]),
    });
    expect(at(html, 'Website')).toBeLessThan(at(html, 'Operations'));
    expect(at(html, 'Operations')).toBeLessThan(at(html, 'Aerie'));
  });

  it('counts the lines by lamp in chips with words, standing first', () => {
    const html = draw({
      read: read([
        train('WEB', { lamp: 'waiting' }),
        train('OPS', { lamp: 'standing' }),
        train('AER', { lamp: 'waiting' }),
        train('DOC', { lamp: 'empty', approvedCount: 0, reviewCount: 0 }),
        train('API', { lamp: 'moving' }),
      ]),
    });
    expect(at(html, '1 standing')).toBeLessThan(at(html, '2 waiting'));
    expect(at(html, '2 waiting')).toBeLessThan(at(html, '1 moving'));
    expect(at(html, '1 moving')).toBeLessThan(at(html, '1 empty'));
  });

  it('heads a line with the mark, the name, the lamp as a word, and the Next sentence as given', () => {
    const html = draw({ read: read([train('OPS', { lamp: 'standing', next: 'OPS-7 has been ready for 14 minutes and Britta has not merged it.' })]) });
    expect(html).toContain('title="Operations"');
    expect(html).toContain('>Operations<');
    expect(html).toContain('hatch-trains-lamp--standing');
    expect(html).toContain('Standing');
    expect(html).toContain('OPS-7 has been ready for 14 minutes and Britta has not merged it.');
  });

  it('falls back to the key for a project it does not know', () => {
    const html = draw({ read: read([train('ZZZ')]) });
    expect(html).toContain('>ZZZ<');
    expect(html).toContain('ZZZ merge train');
  });

  it('draws each build as a word, the commit, and the last arrival with who and when', () => {
    const cases: [string, string][] = [
      ['passes', 'passing'],
      ['fails', 'failing'],
      ['runs', 'running'],
      ['unknown', 'not known'],
    ];
    for (const [build, word] of cases) {
      expect(draw({ read: read([train('OPS', { trunks: [trunk({ build })] })]) })).toContain(`>${word}<`);
    }
    const html = draw({ read: read([train('OPS')]) });
    expect(html).toContain('>main<');
    expect(html).toContain('8c21d0e');
    expect(html).not.toContain('8c21d0e9');
    expect(html).toContain('Last in:');
    expect(html).toContain('OPS-3');
    expect(html).toContain('merged by Britta 2 hours ago');
  });

  it('names a failing trunk\'s checks and the ticket that fixes it', () => {
    const html = draw({
      read: read([train('WEB', { trunks: [trunk({ build: 'fails', failing: ['api', 'web'], fixKey: 'WEB-41' })] })]),
    });
    expect(html).toContain('api, web');
    expect(html).toContain('WEB-41');
    expect(html).toContain('is fixing it.');
  });

  it('draws a trunk for each repository of a multi-repository project, naming each', () => {
    const html = draw({
      read: read([
        train('OPS', {
          trunks: [trunk({ repository: 'forge/ops', trunk: 'main' }), trunk({ repository: 'forge/ops-docs', trunk: 'trunk', build: 'runs', sha: 'abcdef123456', arrival: null })],
        }),
      ]),
    });
    expect(html.split('hatch-trains-trunk-name').length - 1).toBe(2);
    expect(html).toContain('forge/ops-docs');
    expect(html).toContain('>trunk<');
    expect(html).toContain('abcdef1');
  });

  it('draws the driver box: who drives, last heard, last act, who is next', () => {
    const html = draw({ read: read([train('AER')]) });
    expect(html).toContain('Jeff drives');
    expect(html).toContain('heard from 8 seconds ago');
    expect(html).toContain('last acted 2 minutes ago: brought AER-12 current');
    expect(html).toContain('next in line: Annie');
    expect(html).not.toContain('hatch-trains-driver--standing');
  });

  it('draws a standing line\'s box red, with the driver\'s last words', () => {
    const html = draw({
      read: read([
        train('OPS', {
          lamp: 'standing',
          driver: driver({ name: 'Britta', lastWords: { text: 'gh would not merge its pull request', at: ago(660) } }),
          approved: [{ place: 1, key: 'OPS-7', title: 't', type: 'task', priority: 'normal', priorityFrom: null, tags: [], pullRequestUrl: null, state: 'ready', sentence: 's', next: [] }],
        }),
      ]),
    });
    expect(html).toContain('hatch-trains-driver--standing');
    expect(html).toContain('Britta&#x27;s last word on OPS-7, 11 minutes ago:');
    expect(html).toContain('gh would not merge its pull request');
  });

  it('keeps the last words off a line that is not standing', () => {
    const html = draw({ read: read([train('AER', { driver: driver({ lastWords: { text: 'quiet words', at: ago(5) } }) })]) });
    expect(html).not.toContain('quiet words');
  });

  it('says so in the box where nobody can drive', () => {
    const html = draw({ read: read([train('AER', { lamp: 'standing', driver: driver({ name: null, lastHeardAt: null, lastAct: null, nextInLine: null }) })]) });
    expect(html).toContain('Nobody can drive Aerie');
  });

  it('says how many are approved and how many in review, and draws no ticket rows', () => {
    const html = draw({ read: read([train('AER', { approvedCount: 5, reviewCount: 6 })]) });
    expect(html).toContain('<strong>5</strong> approved, <strong>6</strong> in review');
    expect(html).not.toContain('hatch-trains-stop');
  });

  it('folds projects with neither approved nor in review into one foot row, naming any no runner can drive', () => {
    const html = draw({
      read: read([
        train('OPS'),
        train('DOC', { lamp: 'empty', approvedCount: 0, reviewCount: 0 }),
        train('API', { lamp: 'empty', approvedCount: 0, reviewCount: 0, driver: driver({ name: null }) }),
      ]),
    });
    expect(html.split('hatch-trains-line"').length - 1).toBe(1);
    expect(html).toContain('Nothing in review or approved:');
    expect(html).toContain('title="Docs"');
    expect(html).toContain('title="Interface"');
    expect(html).toContain('No runner can drive Interface');
  });

  it('says every folded project has a driver where each does', () => {
    const html = draw({
      read: read([train('OPS'), train('DOC', { lamp: 'empty', approvedCount: 0, reviewCount: 0 })]),
    });
    expect(html).toContain('1 project, each with a driver');
  });

  it('says in one line that nothing is approved or in review, still naming each driver and any undrivable project', () => {
    const html = draw({
      read: read([
        train('DOC', { lamp: 'empty', approvedCount: 0, reviewCount: 0, driver: driver({ name: 'Jeff' }) }),
        train('API', { lamp: 'empty', approvedCount: 0, reviewCount: 0, driver: driver({ name: null }) }),
      ]),
    });
    expect(html).toContain('Nothing is approved or in review in any project.');
    expect(html).not.toContain('hatch-trains-line"');
    expect(html).toContain('driven by Jeff');
    expect(html).toContain('no driver');
    expect(html).toContain('No runner can drive Interface');
  });

  it('says when it was read and how often it reads again, from the read\'s own bounds', () => {
    expect(draw({ read: read([train('OPS')]), everySeconds: 5 })).toContain('Read 3 seconds ago. Reads again every 5 seconds while this is open.');
    expect(draw({ read: read([train('OPS')], 10), everySeconds: 10 })).toContain('Reads again every 10 seconds while this is open.');
  });

  it('keeps the picture on a failed read, and says it failed and how old the picture is', () => {
    const html = draw({ read: read([train('OPS')]), failedAt: READ_AT + 2000, error: 'The connection dropped.', now: READ_AT + 40_000 });
    expect(html).toContain('role="alert"');
    expect(html).toContain('The last read failed. This picture is from 40 seconds ago.');
    expect(html).toContain('The connection dropped.');
    expect(html).toContain('Operations');
    expect(html).toContain('Try again');
  });

  it('says a failed first read failed, and offers to try again', () => {
    const html = draw({ read: null, readAt: null, failedAt: READ_AT, error: 'Not reachable.' });
    expect(html).toContain('role="alert"');
    expect(html).toContain('The merge trains could not be read: Not reachable.');
    expect(html).toContain('Try again');
    expect(html).not.toContain('hatch-trains-lines');
  });

  it('says it is reading before the first read lands', () => {
    const html = draw({ read: null, readAt: null });
    expect(html).toContain('Reading the merge trains');
    expect(html).not.toContain('role="alert"');
  });

  it('draws the button that opens the rules, closed, and none of the buttons a later ticket adds', () => {
    const html = draw({ read: read([train('OPS')]) });
    expect(html).not.toContain('Restart the train');
    expect(html).toContain('How a train runs');
    expect(html).toContain('aria-expanded="false"');
    expect(html).toContain('aria-controls="hatch-trains-rules"');
    expect(html).not.toContain('hatch-trains-how-page');
    expect(html).not.toContain('hatch-trains-rule"');
  });

  describe('the page of rules', () => {
    const decode = (html: string) =>
      html
        .replace(/<[^>]*>/g, '')
        .replace(/&quot;/g, '"')
        .replace(/&#x27;/g, "'")
        .replace(/&amp;/g, '&');
    const count = (html: string, needle: string) => html.split(needle).length - 1;
    const with5 = (seconds: number | null, over: Partial<TrainDriver> = {}) =>
      train('OPS', { driver: driver({ mergeIntervalSeconds: seconds, ...over }) });

    it('has the button before any read has landed, and the page opens above no lines', () => {
      const closed = draw({ read: null, readAt: null });
      expect(closed).toContain('How a train runs');
      expect(closed).toContain('aria-expanded="false"');
      const open = draw({ read: null, readAt: null, rulesOpen: true });
      expect(open).toContain('aria-expanded="true"');
      expect(open).toContain('hatch-trains-how-page');
      expect(open).not.toContain('hatch-trains-rule"');
    });

    it('opens as six numbered rules above the lines, and tells a screen reader it is open', () => {
      const html = draw({ read: read([with5(5)]), rulesOpen: true });
      expect(html).toContain('aria-expanded="true"');
      expect(html).toContain('id="hatch-trains-rules"');
      expect(count(html, 'class="hatch-trains-rule"')).toBe(6);
      expect(html).toContain('<ol class="hatch-trains-rules">');
      for (const title of ['Each project has its own train', 'Only the head moves', 'One runner drives each train']) {
        expect(html).toContain(title);
      }
      expect(at(html, 'hatch-trains-how-page')).toBeLessThan(at(html, 'class="hatch-trains-lines"'));
    });

    it('draws the chips of a rule with the components the rows use', () => {
      const html = draw({ read: read([with5(5)]), rulesOpen: true });
      const page = html.slice(at(html, 'hatch-trains-how-page'), at(html, 'class="hatch-trains-lines"'));
      for (const words of ['Ready to merge', 'Bringing current', 'Waiting on checks', 'Held, needs you', 'Held for the trunk', 'Needs approval', 'Boarding']) {
        expect(page).toContain(`>${words}</span>`);
      }
      expect(page).toContain('hatch-trains-chip hatch-flow-person');
      expect(page).toContain('Going back');
      expect(page).toContain('hatch-queue-marker hatch-trains-mark emergency');
      expect(page).toContain('hatch-queue-marker hatch-trains-mark expedited');
      expect(page).toContain('<span class="hatch-trains-tag">fixes-trunk</span>');
      expect(page).toContain('Jeff drives');
      expect(page).toContain('next in line: Annie');
    });

    it('draws no driver sample where no train has a driver', () => {
      const html = draw({ read: read([train('OPS', { driver: driver({ name: null, nextInLine: null }) })]), rulesOpen: true });
      const page = html.slice(at(html, 'hatch-trains-how-page'), at(html, 'class="hatch-trains-lines"'));
      expect(page).not.toContain(' drives</strong>');
    });

    it('holds the key to who moves a ticket next, all seven, and draws only nobody in red', () => {
      const html = draw({ read: read([with5(5)]), rulesOpen: true });
      const key = html.slice(at(html, '<ul class="hatch-trains-key"'), at(html, 'hatch-trains-how-more'));
      expect(count(key, 'hatch-trains-key-item')).toBe(7);
      expect(count(key, 'hatch-trains-mover--nobody')).toBe(1);
      for (const letter of ['D', 'F', 'R', '#', 'T', 'P', '!']) {
        expect(key).toContain(`aria-hidden="true">${letter}</span>`);
      }
      expect(key).toContain('Nothing on the board will move it');
    });

    it('says every number from the read, and none that it typed', () => {
      const html = draw({ read: { trains: [with5(30)], bounds: { runnerGoneSeconds: 77, watchSeconds: 240, shareSeconds: 5 }, tests: [] }, rulesOpen: true });
      const text = decode(html);
      expect(text).toContain('has not heard from in 77 seconds');
      expect(text).toContain('stays ready for 4 minutes');
      expect(text).toContain('Every 30 seconds the driver merges it');
      expect(text).toContain('Acts on the head alone, every 30 seconds.');
      expect(text).not.toContain('90 seconds');
      expect(text).not.toContain('10 minutes');
    });

    it('does without the interval where no driver says one', () => {
      const text = decode(draw({ read: read([with5(null)]), rulesOpen: true }));
      expect(text).toContain('The driver merges it, brings it current, or waits for its build.');
      expect(text).toContain('Acts on the head alone.');
    });

    it('links to the docs page on review, pull requests and the merge train', () => {
      const html = draw({ read: read([with5(5)]), rulesOpen: true });
      expect(html).toContain('href="/docs/review-pull-requests-and-the-merge-train#the-merge-train"');
    });

    it('leaves the lines as they were, open or closed', () => {
      const trains = [train('OPS', { approved: [row('OPS-1', { place: 1, tags: ['head'] })] }), train('AER')];
      const lines = (html: string) => html.slice(at(html, 'class="hatch-trains-lines"'));
      expect(lines(draw({ read: read(trains), rulesOpen: true }))).toBe(lines(draw({ read: read(trains) })));
    });
  });

  describe('tickets on a line', () => {
    const decode = (html: string) =>
      html
        .replace(/<[^>]*>/g, '')
        .replace(/&lt;/g, '<')
        .replace(/&gt;/g, '>')
        .replace(/&quot;/g, '"')
        .replace(/&#x27;/g, "'")
        .replace(/&amp;/g, '&');

    it('draws every state as a chip with words', () => {
      const states = [
        'ready', 'bringing-current', 'waiting-on-checks', 'in-line', 'held-person', 'held-trunk', 'going-back',
        'rides', 'boarding', 'needs-approval', 'being-fixed', 'pull-request-waiting', 'blocked', 'parked',
      ];
      const html = draw({ read: read([train('OPS', { approved: states.map((s, i) => row(`OPS-${i + 1}`, { state: s, place: i + 1 })) })]) });
      for (const words of ['Ready to merge', 'Bringing current', 'Waiting on checks', 'In line', 'Held, needs you', 'Held for the trunk', 'Going back', 'Rides another ticket', 'Boarding', 'Needs approval', 'Being fixed', 'Pull request waiting', 'Blocked', 'Parked']) {
        expect(html).toContain(words);
      }
      expect(html).toContain('hatch-flow-clear');
      expect(html).toContain('hatch-flow-person');
    });

    it('lists parked rows apart from the line, under their own heading, with no place', () => {
      const parked = [row('OPS-31', { state: 'parked', sentence: 'paused - a person set it aside', next: [{ kind: 'person', words: 'a person' }] })];
      const html = draw({ read: read([train('OPS', { approved: [row('OPS-30', { place: 1 })], parked })]) });
      expect(at(html, 'aria-label="Approved"')).toBeLessThan(at(html, 'aria-label="Parked"'));
      expect(at(html, 'aria-label="Parked"')).toBeLessThan(at(html, 'href="/issues/OPS-31"'));
      expect(at(html, 'href="/issues/OPS-30"')).toBeLessThan(at(html, 'aria-label="Parked"'));
      expect(html).toContain('1 ticket, not in the line');
      expect(html.match(/hatch-trains-place/g)).toHaveLength(1);
      expect(draw({ read: read([train('OPS')]) })).not.toContain('aria-label="Parked"');
    });

    it('keeps a project whose tickets are all parked as a line', () => {
      const parked = [row('OPS-31', { state: 'parked' })];
      const html = draw({ read: read([train('OPS', { lamp: 'empty', approvedCount: 0, reviewCount: 0, parked })]) });
      expect(html).toContain('data-train="OPS"');
    });

    it("keeps the read's order, and labels each change of priority once", () => {
      const approved = [
        row('OPS-21', { place: 1, priority: 'low' }),
        row('OPS-22', { place: 2, priority: 'low' }),
        row('OPS-23', { place: 3, priority: 'emergency' }),
      ];
      const html = draw({ read: read([train('OPS', { approved })]) });
      expect(at(html, 'href="/issues/OPS-21"')).toBeLessThan(at(html, 'href="/issues/OPS-22"'));
      expect(at(html, 'href="/issues/OPS-22"')).toBeLessThan(at(html, 'href="/issues/OPS-23"'));
      expect(html.match(/hatch-trains-priority/g)).toHaveLength(2);
      const flipped = draw({ read: read([train('OPS', { approved: [...approved].reverse() })]) });
      expect(at(flipped, 'href="/issues/OPS-23"')).toBeLessThan(at(flipped, 'href="/issues/OPS-22"'));
      expect(at(flipped, 'href="/issues/OPS-22"')).toBeLessThan(at(flipped, 'href="/issues/OPS-21"'));
    });

    it("draws the read's sentence character for character", () => {
      const sentence = 'Waits for <b>"Jeff"</b> &  two  spaces\'s end';
      const html = draw({ read: read([train('OPS', { approved: [row('OPS-1', { sentence })] })]) });
      expect(decode(html)).toContain(sentence);
    });

    it('links each key to its ticket and draws the head, the movers and a priority mark', () => {
      const html = draw({
        read: read([
          train('OPS', {
            approved: [row('OPS-1', { place: 1, tags: ['head'], priority: 'expedited', next: [{ kind: 'driver', words: 'Jeff' }, { kind: 'nobody', words: 'nobody' }] })],
          }),
        ]),
      });
      expect(html).toContain('href="/issues/OPS-1"');
      expect(html).toContain('hatch-trains-row--head');
      expect(html).toContain('hatch-trains-mover--nobody');
      expect(html).toContain('>!<');
      expect(html).toContain('>1 ticket<');
    });

    it('counts both sections and draws the gate between them', () => {
      const html = draw({
        read: read([train('OPS', { approved: [row('OPS-1'), row('OPS-2'), row('OPS-3')], review: [row('OPS-4', { state: 'needs-approval' })], boards: ['person'], trunks: [trunk({ arrival: null })] })]),
      });
      expect(html).toContain('3 tickets, in the order they merge');
      expect(html).toContain('1 ticket in review');
      expect(at(html, 'an owner or approver moves it')).toBeGreaterThan(at(html, 'href="/issues/OPS-3"'));
      expect(at(html, 'an owner or approver moves it')).toBeLessThan(at(html, 'href="/issues/OPS-4"'));
      expect(html).toContain('hatch-trains-rail--review');
    });

    it('presses a row only where it has a why, closed to start', () => {
      const html = draw({
        read: read([
          train('OPS', {
            approved: [
              row('OPS-1', { why: { position: 1, priority: 'normal', priorityFrom: null, fixesTrunk: false, sentence: 'Nothing is ahead of it.' } }),
              row('OPS-2'),
            ],
          }),
        ]),
      });
      expect(html).toContain('hatch-trains-press');
      expect(html).toContain('aria-expanded="false"');
      const i1 = html.indexOf('href="/issues/OPS-1"');
      const i2 = html.indexOf('href="/issues/OPS-2"');
      expect(html.slice(0, i1)).toContain('hatch-trains-press');
      expect(html.slice(i1, i2)).not.toContain('hatch-trains-press');
    });

    it('draws no Approved section or gate for a project that lands on its trunk', () => {
      const html = draw({
        read: read([train('OPS', { landsOnTrunk: true, approvedCount: 0, review: [row('OPS-9', { state: 'boarding' })], boards: [] })]),
      });
      expect(html).not.toContain('aria-label="Approved"');
      expect(html).not.toContain('hatch-trains-gate');
      expect(html).toContain('this project lands on its trunk, so it has no pull request, no approved column and no train');
      expect(html).toContain('OPS-9');
    });
  });
});

describe('TrainsModal presses', () => {
  const html = (lamp: string, over: Partial<Train> = {}) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <TrainsModal
          open
          onClose={() => {}}
          read={read([train('OPS', { lamp, ...over })])}
          readAt={READ_AT}
          failedAt={null}
          error={null}
          everySeconds={5}
          onRetry={() => {}}
          projects={new Map()}
          cards={[]}
          onTake={() => {}}
          now={READ_AT}
        />
      </MemoryRouter>,
    );

  it('puts Restart on the driver box of a standing line, and only there', () => {
    expect(html('standing')).toContain('hatch-trains-driver-restart');
    expect(html('waiting')).not.toContain('hatch-trains-driver-restart');
    expect(html('moving')).not.toContain('hatch-trains-driver-restart');
  });

  it('greys the box\'s Restart for a caller who may not press, rather than hiding it', () => {
    const election = train('OPS').election;
    const out = html('standing', { election: { ...election, press: { may: false, refusal: 'Only an owner may.' } } });
    expect(out).toMatch(/<button[^>]*class="[^"]*hatch-trains-driver-restart[^"]*"[^>]*disabled=""|<button[^>]*disabled=""[^>]*class="[^"]*hatch-trains-driver-restart/);
  });

  it('says on the line who is chosen, why it does not drive, and who drives instead', () => {
    const election = train('OPS').election;
    const chosen = { runner: 'Annie', by: 'Dana', at: ago(60), drives: false, failedTest: 'checkout', result: 'Cannot drive. It holds no checkout.', instead: 'Jeff' };
    const out = html('waiting', { election: { ...election, chosen } });
    expect(out).toContain('Annie is chosen to drive, but does not. Cannot drive. It holds no checkout. Jeff drives instead.');
  });

  it('draws no control that merges, approves or moves a ticket', () => {
    expect(html('standing')).not.toMatch(/>(Merge|Approve|Move)[^<]*<\/button>/i);
  });
});
