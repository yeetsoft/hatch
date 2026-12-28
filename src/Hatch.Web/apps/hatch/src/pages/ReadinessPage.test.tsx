import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ReadinessBody, ReadinessFailed } from './ReadinessPage';
import { AddAreaButton, AddAreaDialog, MoveUnderDialog, RemoveAreaDialog, RenameAreaDialog } from '../components/AreaDialogs';
import { AreaNoteForm } from '../components/AreaNoteForm';
import { ReadinessChart } from '../components/ReadinessChart';
import { CapabilityHereForm, MoveToLevelForm } from '../components/ReadinessCapabilityForms';
import { GoalForm, SlotBody } from '../components/ReadinessGoal';
import { ReadinessDetail } from '../components/ReadinessDetail';
import { FIRST_VISIT_NOTE } from '../lib/ambitionChanges';
import { levelsOf } from '../lib/readinessLadder';
import type { SinceChoice } from '../lib/readinessSince';
import type {
  CapabilityVerdict,
  Project,
  ReadinessArea,
  ReadinessCapability,
  ReadinessGap,
  ReadinessClimb,
  ReadinessGoal,
  ReadinessLadder,
  ReadinessLevel,
  ReadinessProject,
  ReadinessProposal,
  ReadinessStartedPitch,
  ReadinessRead,
  ReadinessStage,
} from '../types';

/* No DOM runner: the page is drawn from props, as AmbitionsBody is. Static rendering runs no effect, so what a hover
   or a press does is the driver's to check. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const NAMES = ['Not yet at level 1', 'Basic principles', 'Concept', 'Proof of concept', 'Works in the lab', 'Works in a relevant setting', 'Shown in a relevant setting', 'Shown in operation', 'Complete and qualified', 'Proven in operation'];
const STAGE_NAMES = ['Concept', 'Concept', 'Concept', 'Concept', 'Prototype', 'Prototype', 'Beta', 'Live', 'Live', 'Live'];

const levels: ReadinessLevel[] = NAMES.map((name, level) => ({
  level,
  name,
  stage: STAGE_NAMES[level],
  meaning: level === 0 ? '' : `What TRL ${level} means.`,
  proof: level === 0 ? '' : `What proves TRL ${level}.`,
}));

const stages: ReadinessStage[] = [
  { name: 'Concept', from: 1, to: 3, summary: '' },
  { name: 'Prototype', from: 4, to: 5, summary: '' },
  { name: 'Beta', from: 6, to: 6, summary: '' },
  { name: 'Live', from: 7, to: 9, summary: '' },
];

let nextId = 1;

const cap = (over: Partial<ReadinessCapability> = {}): ReadinessCapability => ({
  id: nextId++,
  shortName: 'A capability',
  name: null,
  statement: '',
  howToTell: '',
  level: 3,
  state: 'not_checked',
  stage: 'not_started',
  waitsOnPerson: false,
  newestVerdict: null,
  stoppedHoldingAt: null,
  ambitionKey: null,
  ambitionTitle: null,
  servedBy: [],
  draft: false,
  ...over,
});

const area = (name: string, level: number | null, over: Partial<ReadinessArea> = {}): ReadinessArea => ({
  id: nextId++,
  projectId: 1,
  parentId: null,
  name,
  summary: null,
  level,
  levelName: level === null ? null : NAMES[level],
  levelStage: level === null ? null : STAGE_NAMES[level],
  stops: null,
  capabilities: [],
  levelThen: level,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
  ...over,
});

/** Alerts at 5, with Email alerts under it at 6, and a heading over one more. */
const alerts = area('Alerts', 5, { summary: 'Warnings to the people who asked' });
const partner = cap({ shortName: 'Partner sandbox', level: 6, stage: 'building', servedBy: [{ key: 'AER-152', title: 'Sandbox' }] });
const limits = cap({ shortName: 'Rate limits', level: 6, state: 'does_not_hold' });
const held = cap({ shortName: 'Readings endpoint', level: 5, state: 'holds' });

const projectA: ReadinessProject = {
  id: 1,
  key: 'AER',
  name: 'Aerial',
  areas: [
    { ...alerts, capabilities: [held, partner, limits], stops: { level: 6, levelName: 'Shown', blockers: [
      { capabilityId: partner.id, shortName: partner.shortName, state: 'not_checked', draft: false },
      { capabilityId: limits.id, shortName: limits.shortName, state: 'does_not_hold', draft: false },
    ] } },
    area('Email alerts', 6, { projectId: 1, parentId: alerts.id, summary: 'A warning by email', capabilities: [cap({ level: 6, state: 'holds' })] }),
    area('Stations', null, { summary: 'The hardware in the field' }),
    area('Billing', 0),
  ],
};

const projectB: ReadinessProject = {
  id: 2,
  key: 'BAY',
  name: 'Bayside',
  areas: [area('Mobile app', 9, { projectId: 2, capabilities: [cap({ level: 9, state: 'holds' })] }), area('Reports', 7, { projectId: 2 })],
};

const read = (...projects: ReadinessProject[]): ReadinessRead => ({
  readAt: '2026-12-18T10:42:00Z',
  since: '2026-12-07T12:00:00Z',
  basis: 'visit',
  levels,
  stages,
  projects,
});

const marks: Project[] = [];
const NOW = new Date('2026-12-18T12:00:00Z');

const page = (r: ReadinessRead) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ReadinessBody read={r} marks={marks} now={NOW} offsetMinutes={0} scopeKeys={[]} />
    </MemoryRouter>,
  );

describe('the Pace press', () => {
  it('stands in the heading for every reader where a project is shown, and not where none is', () => {
    expect(page(read(projectA))).toMatch(/<button[^>]*hatch-readiness-pace-press[^>]*>Pace</);
    expect(page(read())).not.toContain('hatch-readiness-pace-press');
  });
});

describe('the page with areas across two projects', () => {
  const html = page(read(projectA, projectB));

  it('draws the lead line over the areas that have a level, a heading not among them', () => {
    expect(html).toContain('<strong>5 areas</strong> on the 1 to 9 TRL scale');
    expect(html).toContain('median <strong>TRL 6</strong>');
    expect(html).toContain('read today at 10:42');
  });

  it('draws the four bands with the count of areas in each', () => {
    for (const word of ['Concept', 'Prototype', 'Beta', 'Live']) expect(html).toContain(`hatch-trl-band__word">${word}<`);
    // Billing at 0 sits in Concept; Alerts at 5 in Prototype; Email alerts at 6 in Beta; Reports at 7 and Mobile app at 9 in Live.
    const counts = [...html.matchAll(/hatch-trl-band__count">(\d+)</g)].map((m) => m[1]);
    expect(counts).toEqual(['1', '1', '1', '2']);
  });

  it('draws a line for each project when there are several: its key, name and count', () => {
    expect(html).toContain('hatch-readiness-project__key">AER<');
    expect(html).toContain('hatch-readiness-project__name">Aerial<');
    expect(html).toContain('3 areas');
    expect(html).toContain('hatch-readiness-project__key">BAY<');
    expect(html).toContain('2 areas');
  });

  it('draws each row as the picture does: name, summary, level and stage, the bar and the sentence', () => {
    expect(html).toMatch(/<button[^>]*class="hatch-readiness-row__title"[^>]*>Alerts</);
    expect(html).toContain('Warnings to the people who asked');
    expect(html).toContain('hatch-readiness-row__number">5<');
    expect(html).toContain('hatch-readiness-row__stage--prototype">Prototype<');
    expect(html).toContain('aria-label="TRL 5 of 9, Prototype; 3 capabilities: 1 holds, 1 in flight, 1 not started."');
    expect(html).toContain('To TRL 6: <strong class="hatch-readiness-row__capability">Partner sandbox</strong> is being built; ');
  });

  it('presses the title to open the area, its aria-expanded and aria-controls following', () => {
    expect(html).toMatch(/<button type="button" class="hatch-readiness-row__title" aria-expanded="false" aria-controls="readiness-detail-\d+">Alerts</);
  });

  it('draws each capability as a focusable dot button that says its name, its look and its epics', () => {
    expect(html).toMatch(/<button type="button" class="hatch-readiness-dot" aria-label="Partner sandbox, In flight, AER-152" data-tip="Partner sandbox, In flight, AER-152">/);
    expect(html).toContain('data-tip="Rate limits, Not started"');
    expect(html).toContain('grid-column:6');
  });

  it('reads an area under another with the one above it, indented', () => {
    expect(html).toContain('hatch-readiness-row hatch-readiness-row--under');
    expect(html).toContain('Email alerts<span class="hatch-visually-hidden">, under Alerts</span>');
  });

  it('draws a note under the sentence, inside its paragraph: the byline in bold, then the words, fresh by default', () => {
    const noted = { ...alerts, note: 'Invite-only for now.', noteBy: 'ada', noteAt: '2026-12-13T09:00:00Z' };
    const row = page(read({ ...projectA, areas: [noted] }));

    expect(row).toContain(
      '<span class="hatch-readiness-row__note hatch-readiness-row__note--fresh"><strong>ada, 13 Dec:</strong> Invite-only for now.</span></p>',
    );
    expect(row.indexOf('hatch-readiness-row__sentence')).toBeLessThan(row.indexOf('hatch-readiness-row__note'));
  });

  it('draws a stale note in the stale class, so it is never taken for a fresh one', () => {
    const noted = { ...alerts, note: 'Invite-only for now.', noteBy: 'ada', noteAt: '2026-12-13T09:00:00Z', noteStale: true };
    const row = page(read({ ...projectA, areas: [noted] }));

    expect(row).toContain('hatch-readiness-row__note hatch-readiness-row__note--stale');
    expect(row).not.toContain('hatch-readiness-row__note--fresh');
  });

  it('draws no note on a row that has none, and none on a heading that kept one', () => {
    expect(page(read(projectA))).not.toContain('hatch-readiness-row__note');

    const kept = { ...projectA.areas[2], note: 'kept, not drawn', noteBy: 'ada', noteAt: '2026-12-13T09:00:00Z' };
    const html = page(read({ ...projectA, areas: [kept] }));
    expect(html).toContain('Stations');
    expect(html).not.toContain('kept, not drawn');
  });

  it('draws a heading as its name and summary alone', () => {
    const heading = html.split('<li ').find((li) => li.includes('hatch-readiness-row--heading')) ?? '';
    expect(heading).toContain('Stations');
    expect(heading).toContain('The hardware in the field');
    for (const absent of ['hatch-readiness-row__number', 'hatch-trl-bar', 'hatch-readiness-row__sentence']) {
      expect(heading).not.toContain(absent);
    }
  });

  it('says nothing is written yet on an area with no capability, and nothing is left to prove at 9', () => {
    expect(html).toContain('Nothing is written yet.');
    expect(html).toContain('Nothing is left to prove.');
    expect(html).toContain('Nothing is written above TRL 6.');
  });
});

describe('a link to one area', () => {
  const linked = (openArea: number) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessBody read={read(projectA, projectB)} marks={marks} now={NOW} offsetMinutes={0} scopeKeys={[]} openArea={openArea} />
      </MemoryRouter>,
    );
  const opened = (html: string) =>
    [...html.matchAll(/aria-expanded="true" aria-controls="readiness-detail-(\d+)"/g)].map((m) => Number(m[1]));

  it("draws that area's row open and no other", () => {
    expect(opened(linked(alerts.id))).toEqual([alerts.id]);
  });

  it('opens none for an id no row holds', () => {
    expect(opened(linked(999999))).toEqual([]);
  });
});

describe('the page narrowed to one project', () => {
  const html = page(read(projectB));

  it('draws that project\'s areas alone, with no line for the project', () => {
    expect(html).toContain('Mobile app');
    expect(html).not.toContain('Alerts');
    expect(html).not.toContain('hatch-readiness-project__head');
    expect(html).toContain('<strong>2 areas</strong>');
  });
});

describe('the parts around the chart', () => {
  const html = page(read(projectA));

  it('names the page and ends its first line with the link that opens the scale', () => {
    expect(html).toContain('<h1>Portfolio</h1>');
    expect(html).toMatch(/<a href="#about-trl"[^>]*>How TRL works<\/a>/);
  });

  it('carries its own class, for the print rules to hang on', () => {
    expect(html).toMatch(/<div class="hatch-page hatch-readiness-page">/);
  });

  it('draws the column heads with each level\'s meaning as its title', () => {
    expect(html).toContain('title="What TRL 4 means."');
    expect(html).toContain('hatch-readiness-heads__name">Works in a relevant setting<');
  });

  it('draws a legend of the five looks', () => {
    for (const word of ['Holds', 'In flight', 'Waiting on a person', 'Stopped holding', 'Not started']) {
      expect(html).toContain(`</span>${word}</li>`);
    }
  });

  it('closes on About TRL with the scale in a disclosure: nine levels, their proof and their count of areas', () => {
    expect(html).toContain('<strong id="about-trl-heading">About TRL.</strong>');
    expect(html).toContain('Stages: Concept 1 to 3 · Prototype 4 and 5 · Beta 6 · Live 7 to 9.');
    expect(html).toContain('<details id="about-trl"');
    expect(html).toContain('Show the scale');
    expect(html).toContain('What proves TRL 9.');
    // One area each at 0 (Billing), 5 (Alerts) and 6 (Email alerts); none at 1.
    expect(html).toContain('hatch-readiness-scale__count">1<');
    expect(html).toContain('hatch-readiness-scale__count">–<');
    expect(html).toContain('TRL 0, Not yet at level 1.');
  });
});

describe('a project with no area', () => {
  it('says so in a sentence, with no route to call: the press that adds one is a person\'s alone', () => {
    const html = page(read({ id: 3, key: 'NEW', name: 'Newcomer', areas: [] }));
    expect(html).toContain('Newcomer has no areas yet.');
    expect(html).not.toContain('POST /api/projects');
  });
});

describe('the read failing', () => {
  const html = renderToStaticMarkup(
    <MemoryRouter>
      <ReadinessFailed error="the server said no" onRetry={() => {}} />
    </MemoryRouter>,
  );

  it('keeps the header and says what failed, with a way to try again', () => {
    expect(html).toContain('<h1>Portfolio</h1>');
    expect(html).toContain('Portfolio could not be read: the server said no');
    expect(html).toContain('Try again');
  });
});

describe('an open area\'s detail', () => {
  const verdict: CapabilityVerdict = {
    id: 1,
    capabilityId: 101,
    verdict: 'holds',
    lookedAt: '2026-12-17T09:00:00Z',
    sha: 'abcdef12345',
    author: 'maya',
    at: '2026-12-17T09:00:00Z',
  };
  const high = cap({
    id: 101,
    shortName: 'Readings endpoint',
    level: 7,
    state: 'holds',
    newestVerdict: verdict,
    ambitionKey: 'AER-1',
    ambitionTitle: 'Readings',
    servedBy: [{ key: 'AER-9', title: 'Readings epic' }],
  });
  const low = cap({ id: 102, shortName: 'Rate limits', level: 3, state: 'does_not_hold' });
  const detailArea = area('Partner API', 7, { capabilities: [high, low] });

  const html = renderToStaticMarkup(
    <MemoryRouter>
      <ReadinessDetail area={detailArea} levels={levels} scopeKeys={[]} now={NOW} offsetMinutes={0} id="readiness-detail-x" />
    </MemoryRouter>,
  );

  it('groups capabilities by level, highest first, each with its number and name heading', () => {
    expect(html.indexOf('>7 Shown in operation<')).toBeGreaterThan(-1);
    expect(html.indexOf('>7 Shown in operation<')).toBeLessThan(html.indexOf('>3 Proof of concept<'));
  });

  it('shows a numbered dot, the short name, the state pill, the statement, the how-to-tell line and the newest verdict', () => {
    expect(html).toContain('hatch-capability-dot');
    expect(html).toContain('>Readings endpoint<');
    expect(html).toContain('>Holds<');
    expect(html).toContain('Holds, maya, 17 Dec, abcdef1');
  });

  it('says a capability has not been checked with no verdict', () => {
    expect(html).toContain('Not checked yet');
  });

  it('links a capability to its ambition and the epics serving it', () => {
    expect(html).toContain('href="/issues/AER-1"');
    expect(html).toContain('>Readings<');
    expect(html).toContain('href="/issues/AER-9"');
    expect(html).toContain('>Readings epic<');
  });

  it('says what is missing above the highest written level', () => {
    expect(html).toContain('Nothing is written at 8 or 9. A goal above 7 needs a capability there first.');
  });

  it('shows Loading for the history before it has answered, with no fetch run under static rendering', () => {
    expect(html).toContain('Loading');
  });
});

describe('a heading\'s detail', () => {
  it('says nothing is written on it', () => {
    const heading = area('Stations', null, { summary: 'The hardware in the field' });
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessDetail area={heading} levels={levels} scopeKeys={[]} now={NOW} offsetMinutes={0} id="readiness-detail-heading" />
      </MemoryRouter>,
    );
    expect(html).toContain('Nothing is written on it.');
  });
});

describe('what moved since', () => {
  const rose = area('Partner API', 5, { levelThen: 4, movedAt: '2026-12-11T09:00:00Z' });
  const fell = area('Forecast model', 6, { levelThen: 7, movedAt: '2026-12-12T09:00:00Z' });
  const still = area('Billing', 4);
  const heading = area('Stations', null);
  const project: ReadinessProject = { id: 1, key: 'AER', name: 'Aerial', areas: [rose, fell, still, heading] };

  const withSince = (basis: 'visit' | 'week', r: ReadinessRead = read(project), choice: SinceChoice = { kind: 'visit' }) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessBody
          read={r}
          marks={marks}
          now={NOW}
          offsetMinutes={0}
          scopeKeys={[]}
          since={{ choice, basis, onChoose: () => {} }}
        />
      </MemoryRouter>,
    );

  const html = withSince('visit');
  const row = (name: string) => html.split('<li ').find((li) => li.includes(`>${name}<`)) ?? '';

  it('says in a risen row what it rose from and when, to the eye and to a screen reader', () => {
    expect(row('Partner API')).toContain('hatch-readiness-row__since--up');
    expect(row('Partner API')).toContain('<span aria-hidden="true">▲ from 4</span><small aria-hidden="true">11 Dec</small>');
    expect(row('Partner API')).toContain('<span class="hatch-visually-hidden">rose from 4 on 11 Dec</span>');
  });

  it('says in a fallen row what it fell from, in the fallen class alone', () => {
    expect(row('Forecast model')).toContain('hatch-readiness-row__since--down');
    expect(row('Forecast model')).toContain('▼ from 7');
    expect(row('Forecast model')).toContain('fell from 7 on 12 Dec');
    expect(html.match(/row__since--down/g)).toHaveLength(1);
  });

  it('draws a dash and no words in a still row', () => {
    expect(row('Billing')).toContain('hatch-readiness-row__since--none"><span aria-hidden="true">–</span></div>');
  });

  it('draws nothing of it on a heading', () => {
    expect(row('Stations')).not.toContain('hatch-readiness-row__since');
  });

  it('counts the moves in the lead line, before the time the page was read', () => {
    expect(html).toContain('1 moved up and 1 fell since 7 Dec');
    expect(html.indexOf('1 moved up')).toBeLessThan(html.indexOf('read today at'));
  });

  it('leaves the lead part out where nothing moved', () => {
    const none = page(read({ ...project, areas: [still, heading] }));
    expect(none).not.toContain('moved up');
    expect(none).not.toContain('fell');
  });

  it('heads the column with the day read from, and lists the choices in its menu', () => {
    expect(html).toContain('hatch-readiness-heads__since">Since 7 Dec</span>');
    expect(html).toContain('Since you last looked');
    expect(html).toContain('The last 7 days');
    expect(html).toContain('The last 30 days');
    expect(html).toContain('type="date"');
    expect(html).toContain('max="2026-12-18"');
  });

  it('names the press "Since you last looked" with no choice made', () => {
    expect(html).toMatch(/<button[^>]*class="hatch-btn hatch-btn--secondary hatch-readiness-since"[^>]*>Since you last looked /);
  });

  it('names the press with the day read from once a choice is made', () => {
    const chosen = withSince('visit', read(project), { kind: 'days', days: 7 });
    expect(chosen).toMatch(/<button[^>]*class="hatch-btn hatch-btn--secondary hatch-readiness-since"[^>]*>Since 7 Dec /);
  });

  it('names the press with the day of an instant a link gave', () => {
    const chosen = withSince('visit', read(project), { kind: 'instant', at: '2026-12-07T12:00:00Z' });
    expect(chosen).toMatch(/<button[^>]*class="hatch-btn hatch-btn--secondary hatch-readiness-since"[^>]*>Since 7 Dec /);
  });

  it('says beside the press that a first visit covers the last week, and only then', () => {
    expect(withSince('week')).toContain(FIRST_VISIT_NOTE);
    expect(html).not.toContain(FIRST_VISIT_NOTE);
  });

  it('draws no press where no project is in scope', () => {
    expect(withSince('visit', read())).not.toContain('hatch-readiness-since');
  });
});

/* Shaping the areas. Static rendering runs no effect and no press, so what is drawn is checked here and what a press
   does is the driver's: ReadinessShapingPageTests. */
const noop = () => {};
const shaped = (r: ReadinessRead) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ReadinessBody read={r} marks={marks} now={NOW} offsetMinutes={0} scopeKeys={[]} canShape onChanged={noop} />
    </MemoryRouter>,
  );

describe('the page for a person who may shape the areas', () => {
  it('draws Add an area in the header', () => {
    const html = shaped(read(projectA));

    expect(html).toMatch(/<header[^>]*>[\s\S]*Add an area[\s\S]*<\/header>/);
    expect(html).toContain('hatch-readiness-add');
  });

  it('draws no Add an area where no project is in scope, since there is none to add to', () => {
    expect(shaped(read())).not.toContain('Add an area');
  });

  it('draws it in the empty sentence of a project with no area, in place of the route', () => {
    const empty: ReadinessProject = { id: 3, key: 'EMP', name: 'Empty', areas: [] };
    const html = shaped(read(empty));

    expect(html).toContain('Empty has no areas yet.');
    expect(html).not.toContain('POST /api/projects');
    expect(html.match(/Add an area/g)).toHaveLength(2);
  });
});

describe('the proposals at the foot of a project', () => {
  const proposal = (over: Partial<ReadinessProposal>): ReadinessProposal => ({
    id: 1,
    title: 'An idea',
    sourceKind: 'person',
    source: 'Ada',
    asked: 1,
    createdAt: '2026-12-10T09:00:00Z',
    agents: { yes: 0, yesDesign: 0, no: 0 },
    level: 2,
    levelName: 'Sketched',
    ...over,
  });

  const listed = [
    proposal({ id: 11, title: 'Quiet <b>hours</b> **now**', agents: { yes: 2, yesDesign: 1, no: 0 }, asked: 4 }),
    proposal({ id: 12, title: 'Weekly digest', sourceKind: 'brainstorm', source: 'AER-12' }),
    proposal({ id: 13, title: 'Export', sourceKind: 'key', source: 'builder' }),
    proposal({ id: 14, title: 'Dark mode', sourceKind: 'outside', source: 'forum', level: 1, levelName: 'Heard' }),
  ];

  it('draws a row for each: the title as plain text, the level name, the source, the agents and the times asked', () => {
    const html = page(read({ ...projectA, proposals: listed, proposalsMore: 0 }));

    expect(html).toContain('>Proposals</h3>');
    expect(html).toContain('Quiet &lt;b&gt;hours&lt;/b&gt; **now**');
    expect(html).toContain('<span>Sketched</span><span>from Ada</span><span>Agents: 2 yes, 1 yes with design</span><span>asked for 4 times</span>');
    expect(html).toContain('<span>Sketched</span><span>from brainstorm AER-12</span></span>');
    expect(html).toContain('<span>from builder (key)</span>');
    expect(html).toContain('<span>Heard</span><span>from forum</span></span>');
    expect(html.match(/class="hatch-readiness-proposal"/g)).toHaveLength(4);
  });

  it('makes each row one link to its pitch, with nothing to press inside it', () => {
    const html = page(read({ ...projectA, proposals: listed, proposalsMore: 0 }));
    const rows = html.slice(html.indexOf('hatch-readiness-proposals__rows'), html.indexOf('</section>'));

    expect(rows).toContain('href="/portfolio?filter=has-proposal&amp;pitch=11"');
    expect(rows.match(/<a /g)).toHaveLength(4);
    expect(rows).not.toContain('<button');
  });

  it('counts the rest where more wait than it lists', () => {
    const html = page(read({ ...projectA, proposals: listed, proposalsMore: 3 }));

    expect(html).toMatch(/href="\/portfolio\?filter=has-proposal"[^>]*>3 more under Proposals<\/a>/);
  });

  it('draws them under a project that has no areas yet', () => {
    const empty: ReadinessProject = { id: 3, key: 'EMP', name: 'Empty', areas: [], proposals: listed, proposalsMore: 0 };
    const html = page(read(empty));

    expect(html).toContain('Empty has no areas yet.');
    expect(html).toContain('href="/portfolio?filter=has-proposal&amp;pitch=11"');
  });

  it('draws nothing for a project with none', () => {
    for (const project of [projectA, { ...projectA, proposals: [], proposalsMore: 0 }]) {
      const html = page(read(project));
      expect(html).not.toContain('hatch-readiness-proposal');
      expect(html).not.toContain('Proposals');
    }
  });
});

describe('what agents started, under the proposals', () => {
  const start = (over: Partial<ReadinessStartedPitch>): ReadinessStartedPitch => ({
    pitchId: 21,
    title: 'Quiet hours',
    key: 'ci',
    call: 'yes',
    at: '2026-12-16T12:00:00Z',
    ...over,
  });

  const starts = [
    start({ reason: '**asked** <b>twice</b>', areaId: 7, areaName: 'Quiet hours' }),
    start({ pitchId: 22, title: 'Weekly <i>digest</i>', call: 'yes_design', at: '2026-12-13T12:00:00Z' }),
  ];

  const rows = (html: string) => html.slice(html.indexOf('hatch-readiness-started__rows'), html.indexOf('</section>'));

  it('draws a row for each, linked to its pitch and to its area, with the key, the call, the day and the reason', () => {
    const html = page(read({ ...projectA, startedByAgents: starts }));

    expect(html).toContain('>Started by agents</h3>');
    expect(rows(html)).toContain('href="/portfolio?filter=has-proposal&amp;pitch=21"');
    expect(rows(html)).toContain('href="/portfolio?area=7"');
    expect(rows(html)).toContain('<span>ci said yes</span><span>16 Dec</span>');
    expect(rows(html)).toContain('<span>ci said yes, with design</span><span>13 Dec</span>');
  });

  it('gives a pitch whose area was removed no area link', () => {
    const html = page(read({ ...projectA, startedByAgents: [starts[1]] }));

    expect(rows(html)).toContain('href="/portfolio?filter=has-proposal&amp;pitch=22"');
    expect(rows(html)).not.toContain('/portfolio?area=');
    expect(rows(html).match(/<a /g)).toHaveLength(1);
  });

  it("keeps markup in a title or a reason as text", () => {
    const html = page(read({ ...projectA, startedByAgents: starts }));

    expect(html).toContain('**asked** &lt;b&gt;twice&lt;/b&gt;');
    expect(html).toContain('Weekly &lt;i&gt;digest&lt;/i&gt;');
  });

  it('draws them after the proposals', () => {
    const proposals: ReadinessProposal[] = [
      { id: 1, title: 'An idea', sourceKind: 'person', source: 'Ada', asked: 1, createdAt: '2026-12-10T09:00:00Z',
        agents: { yes: 0, yesDesign: 0, no: 0 }, level: 2, levelName: 'Sketched' },
    ];
    const html = page(read({ ...projectA, proposals, startedByAgents: starts }));

    expect(html.indexOf('>Proposals</h3>')).toBeGreaterThan(-1);
    expect(html.indexOf('>Started by agents</h3>')).toBeGreaterThan(html.indexOf('>Proposals</h3>'));
  });

  it('draws nothing where nothing was started', () => {
    for (const project of [projectA, { ...projectA, startedByAgents: [], allowance: { perDay: 2, startedInDay: 0, holdsNothing: false } }]) {
      const html = page(read(project));
      expect(html).not.toContain('hatch-readiness-started');
      expect(html).not.toContain('Started by agents');
    }
  });
});

describe('Download PDF in the heading', () => {
  const press = 'hatch-readiness-download';

  it('follows Since and Add an area, in the header', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessBody
          read={read(projectA)}
          marks={marks}
          now={NOW}
          offsetMinutes={0}
          scopeKeys={[]}
          canShape
          onChanged={noop}
          since={{ choice: { kind: 'visit' } as SinceChoice, basis: 'visit', onChoose: noop }}
        />
      </MemoryRouter>,
    );

    const since = html.indexOf('hatch-readiness-since"');
    const add = html.indexOf('hatch-readiness-add');
    const download = html.indexOf(press);

    expect(since).toBeGreaterThan(-1);
    expect(add).toBeGreaterThan(since);
    expect(download).toBeGreaterThan(add);
    expect(html).toMatch(/<header[^>]*>[\s\S]*Download PDF[\s\S]*<\/header>/);
  });

  it('shows for a browser that may not shape the areas, since a key may read the file', () => {
    const html = page(read(projectA));

    expect(html).toContain(press);
    expect(html).toContain('Download PDF');
    expect(html).not.toContain('Add an area');
  });

  it('is absent where no project is in scope', () => {
    expect(page(read())).not.toContain('Download PDF');
    expect(shaped(read())).not.toContain('Download PDF');
  });
});

describe('Shape the next levels', () => {
  const PRESS = 'Shape the next levels';
  const detail = (a: ReadinessArea, shape: boolean) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessDetail
          area={a}
          levels={levels}
          scopeKeys={[]}
          now={NOW}
          offsetMinutes={0}
          id="d"
          shape={shape ? { project: projectA, onChanged: noop } : undefined}
        />
      </MemoryRouter>,
    );
  const waiting = { state: 'waiting' as const, place: 3, issueKey: null, askedBy: 'maya', askedAt: '2026-12-18T09:00:00Z' };

  it('has no press in the heading: asking for one area is its own page, asking for several is the list\'s', () => {
    expect(shaped(read(projectA))).not.toContain('hatch-readiness-shape-press');
    expect(shaped(read(projectA))).not.toContain(PRESS);
  });

  it('is a link to the area\'s own page in its open detail, for that person alone', () => {
    expect(detail(alerts, true)).toMatch(/<a[^>]*href="\/readiness\/products\/\d+\/next-levels"[^>]*>Shape the next levels<\/a>/);
    expect(detail(alerts, true)).toContain('aria-label="Shape the next levels: Alerts"');
    expect(detail(alerts, false)).not.toContain(PRESS);
    expect(detail(alerts, false)).not.toContain('Next levels');
  });

  it('gives way to Withdraw while an ask waits, and says so to any reader', () => {
    const asked = { ...alerts, shaping: waiting };

    expect(detail(asked, true)).toContain('Waiting to be shaped, 3rd in line');
    expect(detail(asked, true)).toContain('aria-label="Withdraw: Alerts"');
    expect(detail(asked, true)).not.toContain(PRESS);
    expect(detail(asked, false)).toContain('Waiting to be shaped, 3rd in line');
    expect(detail(asked, false)).not.toContain('Withdraw');
  });

  it('links the ticket that is shaping it, with no press and no Withdraw', () => {
    const html = detail({ ...alerts, shaping: { ...waiting, state: 'under_way', place: null, issueKey: 'AER-12' } }, true);

    expect(html).toMatch(/<a[^>]*href="\/issues\/AER-12"[^>]*>AER-12<\/a> is shaping it/);
    expect(html).not.toContain(PRESS);
    expect(html).not.toContain('Withdraw');
  });

  it('says how many drafts there are and at which levels, to any reader, and leads to the page that reads them', () => {
    const drafted = { ...alerts, capabilities: [cap({ level: 5, draft: true }), cap({ level: 5, draft: true }), cap({ level: 6, draft: true })] };

    for (const shape of [true, false]) {
      expect(detail(drafted, shape)).toMatch(/<a[^>]*href="\/readiness\/products\/\d+\/next-levels"[^>]*>2 drafts at TRL 5, 1 at TRL 6<\/a>/);
      expect(detail(drafted, shape)).not.toContain(PRESS);
    }
  });

  it('draws nothing of it on a heading', () => {
    expect(detail(area('Platform', null), true)).not.toContain('Next levels');
  });
});

describe('Post to Slack on a schedule in the heading', () => {
  const post = { projects: [] as Project[], isScoped: false };
  const withPost = (r: ReadinessRead) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessBody read={r} marks={marks} now={NOW} offsetMinutes={0} scopeKeys={[]} post={post} />
      </MemoryRouter>,
    );

  it('follows Download PDF, in the header', () => {
    const html = withPost(read(projectA));

    expect(html.indexOf('hatch-readiness-post')).toBeGreaterThan(html.indexOf('hatch-readiness-download'));
    expect(html).toMatch(/<header[^>]*>[\s\S]*Download PDF[\s\S]*Post to Slack on a schedule[\s\S]*<\/header>/);
  });

  it('shows even where no project in scope has an area yet', () => {
    expect(withPost(read())).toContain('Post to Slack on a schedule');
  });

  it('is absent without post', () => {
    expect(page(read(projectA))).not.toContain('Post to Slack on a schedule');
    expect(page(read(projectA))).not.toContain('hatch-readiness-post');
  });
});

describe('the page for a browser that may not', () => {
  it('draws no press and no route, whether it passes canShape false or nothing at all', () => {
    const empty: ReadinessProject = { id: 3, key: 'EMP', name: 'Empty', areas: [] };

    for (const html of [page(read(projectA)), page(read(empty))]) {
      expect(html).not.toContain('Add an area');
      expect(html).not.toContain('hatch-readiness-add');
      expect(html).not.toContain('POST /api/projects');
    }
  });

  it('draws no This area line in an open area\'s detail', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessDetail area={alerts} levels={levels} scopeKeys={[]} now={NOW} offsetMinutes={0} id="d" />
      </MemoryRouter>,
    );

    expect(html).not.toContain('This area');
  });
});

describe('the This area line in an open area', () => {
  const detail = (a: ReadinessArea, p: ReadinessProject) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessDetail area={a} levels={levels} scopeKeys={[]} now={NOW} offsetMinutes={0} id="d" shape={{ project: p, onChanged: noop }} />
      </MemoryRouter>,
    );

  const top = projectA.areas[0];
  const under = projectA.areas[1];
  const heading = projectA.areas[2];
  const billing = projectA.areas[3];

  it('names each press for its area, so a screen reader hears which', () => {
    const html = detail(heading, projectA);

    expect(html).toContain('hatch-readiness-areafoot__cap">This area<');
    for (const press of ['Rename', 'Move up', 'Move down', 'Move under', 'Remove']) {
      expect(html).toContain(`aria-label="${press}: Stations"`);
    }
  });

  it('offers Note on an area, named for it, and on a heading neither Note nor its field', () => {
    expect(detail(top, projectA)).toContain('aria-label="Note: Alerts"');
    expect(detail(billing, projectA)).toContain('aria-label="Note: Billing"');
    expect(detail(heading, projectA)).not.toContain('Note: Stations');
  });

  it('says an area with areas under it stays at the top level, and offers neither Move under nor Remove', () => {
    const html = detail(top, projectA);

    expect(html).toContain('Alerts has 1 area under it, so it stays at the top level and cannot be removed while it is there.');
    expect(html).not.toContain('aria-label="Move under: Alerts"');
    expect(html).not.toContain('aria-label="Remove: Alerts"');
    expect(html).toContain('aria-label="Rename: Alerts"');
  });

  it('says how many capabilities an area holds and offers no Remove', () => {
    const html = detail({ ...billing, capabilities: [cap(), cap()] }, projectA);

    expect(html).toContain('Billing holds 2 capabilities, so it cannot be removed while they are written on it.');
    expect(html).not.toContain('aria-label="Remove: Billing"');
    expect(html).toContain('aria-label="Move under: Billing"');
  });

  it('draws no Move up on the first sibling and no Move down on the last', () => {
    const first = detail(top, projectA);
    const last = detail(billing, projectA);

    expect(first).not.toContain('aria-label="Move up: Alerts"');
    expect(first).toContain('aria-label="Move down: Alerts"');
    expect(last).toContain('aria-label="Move up: Billing"');
    expect(last).not.toContain('aria-label="Move down: Billing"');
  });

  it('puts the line after both columns, last in the detail', () => {
    const html = detail(under, projectA);

    expect(html.indexOf('hatch-readiness-areafoot"')).toBeGreaterThan(html.indexOf('hatch-readiness-detail__capabilities'));
  });
});

describe('the field a note is written in', () => {
  const form = (a: ReadinessArea) =>
    renderToStaticMarkup(<AreaNoteForm area={a} onChanged={noop} onClose={noop} />);

  it('holds the note where there is one, with Save, Clear and Cancel named for the area', () => {
    const html = form({ ...alerts, note: 'Invite-only for now.', noteBy: 'ada', noteAt: '2026-12-13T09:00:00Z' });

    expect(html).toContain('>Invite-only for now.</textarea>');
    for (const press of ['Save the note', 'Clear the note', 'Cancel the note']) {
      expect(html).toContain(`aria-label="${press}: Alerts"`);
    }
    expect(html).not.toMatch(/aria-label="Clear the note: Alerts"[^>]*disabled/);
  });

  it('starts empty with Save and Clear both off where the area has no note', () => {
    const html = form(alerts);

    expect(html).toMatch(/<textarea[^>]*><\/textarea>/);
    expect(html).toMatch(/aria-label="Save the note: Alerts"[^>]*disabled|disabled[^>]*aria-label="Save the note: Alerts"/);
    expect(html).toMatch(/aria-label="Clear the note: Alerts"[^>]*disabled|disabled[^>]*aria-label="Clear the note: Alerts"/);
  });

  it('is a group Escape cancels, labelled for the area', () => {
    expect(form(alerts)).toContain('role="group" aria-label="Note: Alerts"');
  });

  it('says in a sentence, and holds Save off, where the note is over 300 characters, keeping what was typed', () => {
    const html = form({ ...alerts, note: 'n'.repeat(301), noteBy: 'ada', noteAt: '2026-12-13T09:00:00Z' });

    expect(html).toContain('A note is at most 300 characters; this one is 301.');
    expect(html).toContain('n'.repeat(301));
    expect(html).toMatch(/aria-label="Save the note: Alerts"[^>]*disabled|disabled[^>]*aria-label="Save the note: Alerts"/);
  });
});

describe('the open chart for a person who may shape', () => {
  it('draws the line on no row until one is opened - the open set starts empty', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessChart
          projects={[projectA]}
          levels={levels}
          marks={marks}
          scopeKeys={[]}
          now={NOW}
          since="2026-12-07T12:00:00Z"
          offsetMinutes={0}
          canShape
          onChanged={noop}
        />
      </MemoryRouter>,
    );

    expect(html).not.toContain('This area');
  });
});

describe('the dialogs, drawn open from props', () => {
  it('Add an area: name, summary and Under with No area first and the counts; no Project select for one project', () => {
    const html = renderToStaticMarkup(<AddAreaDialog open projects={[projectA]} onClose={noop} onChanged={noop} />);

    expect(html).toContain('Add an area');
    expect(html).toContain('maxLength="60"');
    expect(html).toContain('maxLength="300"');
    expect(html.indexOf('No area (the top level)')).toBeLessThan(html.indexOf('>Alerts · 1 under it<'));
    expect(html).not.toContain('Project to add the area to');
    expect(html).toContain('Add the area');
  });

  it('Add an area: a Project select comes first where there are several', () => {
    const html = renderToStaticMarkup(<AddAreaDialog open projects={[projectA, projectB]} onClose={noop} onChanged={noop} />);

    expect(html.indexOf('Project to add the area to')).toBeGreaterThan(-1);
    expect(html.indexOf('Project to add the area to')).toBeLessThan(html.indexOf('New area&#x27;s name'));
    expect(html).toContain('AER · Aerial');
    expect(html).toContain('BAY · Bayside');
  });

  it('Add an area: starts on the project the press belongs to', () => {
    const html = renderToStaticMarkup(
      <AddAreaDialog open projects={[projectA, projectB]} projectId={2} onClose={noop} onChanged={noop} />,
    );

    expect(html).toContain('>Mobile app<');
    expect(html).not.toContain('>Alerts');
  });

  it('draws nothing of a dialog that is shut', () => {
    expect(renderToStaticMarkup(<AddAreaDialog open={false} projects={[projectA]} onClose={noop} onChanged={noop} />)).not.toContain('Add the area');
    expect(renderToStaticMarkup(<RenameAreaDialog area={null} onClose={noop} onChanged={noop} />)).not.toContain('Save');
    expect(renderToStaticMarkup(<RemoveAreaDialog area={null} onClose={noop} onChanged={noop} />)).not.toContain('Remove it');
  });

  it('Rename: starts on the area\'s own name and summary', () => {
    const html = renderToStaticMarkup(<RenameAreaDialog area={alerts} onClose={noop} onChanged={noop} />);

    expect(html).toContain('Rename Alerts');
    expect(html).toContain('value="Alerts"');
    expect(html).toContain('value="Warnings to the people who asked"');
  });

  it('Move under: lists the top-level areas but itself, says what stays whatever its place, and that it goes last', () => {
    const billingArea = projectA.areas[3];
    const html = renderToStaticMarkup(<MoveUnderDialog area={billingArea} project={projectA} onClose={noop} onChanged={noop} />);

    expect(html).toContain('Billing keeps its capabilities, its level and its goal wherever it sits.');
    expect(html).toContain('goes last among the areas under the one you choose');
    expect(html).toContain('>Alerts · 1 under it<');
    expect(html).not.toContain('>Billing<');
    // Already at the top level, so the top level is not a place to move to.
    expect(html).not.toContain('No area (the top level)');
  });

  it('Move under: an area under another may go to the top level, but not back where it is', () => {
    const html = renderToStaticMarkup(<MoveUnderDialog area={projectA.areas[1]} project={projectA} onClose={noop} onChanged={noop} />);

    expect(html).toContain('No area (the top level)');
    expect(html).not.toContain('>Alerts');
  });

  it('Remove: asks first, with a way out', () => {
    const html = renderToStaticMarkup(<RemoveAreaDialog area={projectA.areas[3]} onClose={noop} onChanged={noop} />);

    expect(html).toContain('Remove Billing?');
    expect(html).toContain('Leave it');
    expect(html).toContain('Remove it');
  });

  it('the header press is a button saying what it does', () => {
    const html = renderToStaticMarkup(<AddAreaButton projects={[projectA]} onChanged={noop} />);

    expect(html).toMatch(/<button[^>]*class="[^"]*hatch-readiness-add[^"]*"[^>]*>Add an area<\/button>/);
  });
});

describe('writing capabilities into an area', () => {
  const detail = (a: ReadinessArea, canShape: boolean) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessDetail
          area={a}
          levels={levels}
          scopeKeys={[]}
          now={NOW}
          offsetMinutes={0}
          id="d"
          shape={canShape ? { project: projectA, onChanged: noop } : undefined}
        />
      </MemoryRouter>,
    );

  const written = projectA.areas[0];
  const empty = projectA.areas[3];
  const heading = projectA.areas[2];

  it('draws both presses at the foot of every open area, a heading\'s too, each named for it', () => {
    for (const a of [written, empty, heading]) {
      const html = detail(a, true);
      expect(html).toContain(`aria-label="Add a capability: ${a.name}"`);
      expect(html).toContain(`aria-label="Add an existing capability: ${a.name}"`);
    }
  });

  it('draws Edit and Move to level on each capability, named for it', () => {
    const html = detail(written, true);
    for (const name of ['Readings endpoint', 'Partner sandbox', 'Rate limits']) {
      expect(html).toContain(`aria-label="Edit: ${name}"`);
      expect(html).toContain(`aria-label="Move to level: ${name}"`);
    }
  });

  it('draws none of those presses for a browser that may not', () => {
    const html = detail(written, false);
    expect(html).not.toContain('Add a capability');
    expect(html).not.toContain('Add an existing capability');
    expect(html).not.toContain('>Edit<');
    expect(html).not.toContain('Move to level');
  });

  it('tells a person how to start an empty area, and a browser that may not only that it is empty', () => {
    expect(detail(empty, true)).toContain('Nothing is written yet. Add a capability at the level it proves.');
    expect(detail(empty, true)).not.toContain('Nothing is written on it.');
    expect(detail(empty, false)).toContain('Nothing is written on it.');
    expect(detail(empty, false)).not.toContain('Nothing is written yet');
  });

  const form = (capability?: ReadinessCapability) =>
    renderToStaticMarkup(
      <CapabilityHereForm area={written} levels={levels} capability={capability} onChanged={noop} onClose={noop} />,
    );

  it('opens a new one on Choose a level, with no meaning line and the press off', () => {
    const html = form();
    expect(html).toContain('<option value="" selected="">Choose a level</option>');
    expect(html).toContain('>6 · Shown in a relevant setting</option>');
    expect(html).not.toContain('>0 · ');
    expect(html).not.toContain('What proves it');
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*aria-label="Add the capability: Alerts"/);
    expect(html).not.toContain('Take out of the area');
  });

  it('opens an edit filled, its level\'s meaning under the select, with a way to take it out or remove it', () => {
    const html = form({ ...limits, name: 'Rate limits', statement: 'Calls are limited.', howToTell: 'Call it.' });
    expect(html).toContain('<option value="6" selected="">');
    expect(html).toContain('hatch-readiness-means--beta');
    expect(html).toContain('<strong>TRL 6, Beta.</strong> What TRL 6 means. <strong>What proves it:</strong> What proves TRL 6.');
    expect(html).toContain('value="Rate limits"');
    expect(html).toContain('value="Calls are limited."');
    expect(html).toContain('value="Call it."');
    for (const press of ['Save', 'Cancel', 'Take out of the area', 'Remove']) {
      expect(html).toContain(`aria-label="${press}: Rate limits"`);
    }
    // Only the name is held short as it is typed: a long line is the server's to refuse, in words.
    expect(html.match(/maxLength="\d+"/g)).toEqual(['maxLength="60"']);
  });

  it('opens an edit of one with no written name on an empty Name, not the short name standing in', () => {
    const html = form({ ...limits, name: null });
    expect(html).toMatch(/value="" aria-label="Name, optional: Rate limits"|aria-label="Name, optional: Rate limits"[^>]*value=""/);
  });

  it('holds Move off until another level is chosen', () => {
    const html = renderToStaticMarkup(
      <MoveToLevelForm area={written} levels={levels} capability={limits} onChanged={noop} onClose={noop} />,
    );
    expect(html).toContain('<option value="6" selected="">');
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*aria-label="Move: Rate limits"/);
  });
});

describe('an area\'s goal', () => {
  const goal = (over: Partial<ReadinessGoal> = {}): ReadinessGoal => ({
    level: 7,
    levelName: 'Shown in operation',
    by: '2027-06-30',
    met: false,
    pastDate: false,
    nothingWritten: false,
    gap: [],
    ...over,
  });

  const sandbox = cap({ id: 301, shortName: 'Partner sandbox', level: 6, stage: 'building', servedBy: [{ key: 'AER-152', title: 'Sandbox' }] });
  const limits = cap({ id: 302, shortName: 'Rate limits', level: 6, state: 'does_not_hold', ambitionKey: 'AER-3', ambitionTitle: 'Partners' });
  const live = cap({ id: 303, shortName: 'Two partners live', level: 7 });
  const held = cap({ id: 304, shortName: 'Readings endpoint', level: 5, state: 'holds' });
  const gapOf = (c: ReadinessCapability) => ({ capabilityId: c.id, shortName: c.shortName, level: c.level, state: c.state, stage: c.stage });
  const capabilities = [held, sandbox, limits, live];

  const unmet = area('Partner API', 5, { capabilities, goal: goal({ gap: [sandbox, limits, live].map(gapOf) }) });

  const detail = (a: ReadinessArea, canShape = false) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessDetail
          area={a}
          levels={levels}
          scopeKeys={[]}
          now={NOW}
          offsetMinutes={0}
          id="d"
          shape={canShape ? { project: projectA, onChanged: noop } : undefined}
        />
      </MemoryRouter>,
    );

  const row = (a: ReadinessArea) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessChart
          projects={[{ ...projectA, areas: [a] }]}
          levels={levels}
          marks={marks}
          scopeKeys={[]}
          now={NOW}
          since="2026-12-07T12:00:00Z"
          offsetMinutes={0}
        />
      </MemoryRouter>,
    );

  describe('on its row', () => {
    const html = row(unmet);

    it('hatches the gap, marks the goal cell and names the goal over the dots, hidden from a screen reader', () => {
      expect(html.match(/hatch-trl-bar__cell--gap/g)).toHaveLength(2);
      expect(html).toContain('hatch-trl-bar__cell--goal"');
      expect(html).toContain('class="hatch-readiness-goalline" aria-hidden="true"');
      expect(html).toContain('hatch-readiness-goalline__label--unmet" style="grid-column:7">Goal · 30 Jun<');
      expect(html).toContain('hatch-readiness-row__bar hatch-readiness-row__bar--goal');
      expect(html).toContain('goal 7 by 30 June;');
    });

    it('writes the caption without a day, end-aligned at 9, in the warning ink once past and the met one apart', () => {
      expect(row(area('A', 5, { goal: goal({ level: 9, by: null }) }))).toContain('--unmet hatch-readiness-goalline__label--end" style="grid-column:9">Goal<');
      expect(row(area('A', 5, { goal: goal({ pastDate: true }) }))).toContain('goalline__label--past');
      expect(row(area('A', 7, { goal: goal({ met: true }) }))).toContain('goalline__label--met');
    });

    it('draws nothing of a goal on a row with none, which stays as tall as it was', () => {
      const none = row(area('A', 5));
      expect(none).not.toContain('goalline');
      expect(none).not.toContain('--goal');
      expect(none).not.toContain('goal ');
    });
  });

  describe('on the page', () => {
    it('counts the goals in the lead, the past ones in the warning ink, and puts the hatch in the legend', () => {
      const withGoals = { ...projectA, areas: [area('A', 5, { goal: goal() }), area('B', 5, { goal: goal({ pastDate: true }) }), area('C', 5)] };
      const html = page(read(withGoals));

      expect(html).toContain('<strong>2 goals</strong>, <span class="hatch-readiness-lead__warn">1 past its date</span>');
      expect(html).toContain('hatch-readiness-legend__gap');
      expect(html).toContain('The gap to a goal');
    });

    it('leaves the goal part out of the lead with none set', () => {
      expect(page(read(projectB))).not.toMatch(/\d+ goals?</);
      expect(page(read(projectB))).not.toContain('lead__warn');
    });
  });

  describe('the Goal part', () => {
    it('stands first in the left column, over History, for a person who may not shape too', () => {
      const html = detail(unmet);

      expect(html.indexOf('hatch-readiness-detail__left')).toBeLessThan(html.indexOf('>Goal<'));
      expect(html.indexOf('>Goal<')).toBeLessThan(html.indexOf('>History<'));
    });

    it('says where an area with no goal stands, with Set a goal for one who may shape and nothing for one who may not', () => {
      const none = area('Billing', 4);

      expect(detail(none)).toContain('No goal is set. Billing stands at TRL 4.');
      expect(detail(none)).not.toContain('Set a goal');
      expect(detail(none, true)).toContain('aria-label="Set a goal: Billing"');
    });

    it('has nothing left to aim at at 9, and no press', () => {
      const top = area('Billing', 9);

      expect(detail(top, true)).toContain('nothing left to aim at');
      expect(detail(top, true)).not.toContain('Set a goal');
    });

    it('draws a heading with no Goal part', () => {
      expect(detail(area('Stations', null), true)).not.toContain('>Goal<');
    });

    it('draws the goal, its level\'s name, its day with the year, and the gap in level order with what is behind each', () => {
      const html = detail(unmet);

      expect(html).toContain('TRL 7</strong>');
      expect(html).toContain('<span>Shown in operation</span>');
      expect(html).toContain('by 30 Jun 2027');
      expect(html).toContain('The gap: 3 capabilities between TRL 5 and 7 that do not hold yet.');
      expect(html.indexOf('Partner sandbox')).toBeLessThan(html.indexOf('Rate limits'));
      expect(html).toMatch(/In flight · <span><a href="\/issues\/AER-152"[^>]*>AER-152<\/a><\/span> is being built/);
      expect(html).toMatch(/Not started · driven by <a href="\/issues\/AER-3"[^>]*>Partners<\/a>/);
      expect(html).toContain('Not started · Not checked yet');
    });

    it('warns of a goal past its date, and says nothing is written where nothing is', () => {
      const html = detail(area('A', 5, { capabilities, goal: goal({ pastDate: true, nothingWritten: true }) }));

      expect(html).toContain('hatch-readiness-goal__past">past its date<');
      expect(html).toContain('Nothing is written at TRL 7 or above. A goal cannot be met until something is.');
      expect(detail(unmet)).not.toContain('Nothing is written at TRL 7');
    });

    it('draws Met with Set the next and Clear, and no gap', () => {
      const html = detail(area('A', 7, { capabilities, goal: goal({ met: true }) }), true);

      expect(html).toContain('hatch-readiness-goal__met">Met<');
      expect(html).toContain('aria-label="Set the next goal: A"');
      expect(html).toContain('aria-label="Clear the goal: A"');
      expect(html).not.toContain('The gap:');
    });

    it('presses Change and Clear on an unmet goal, each naming its area, only for one who may shape', () => {
      const shaped = detail(unmet, true);

      expect(shaped).toContain('aria-label="Change the goal: Partner API"');
      expect(shaped).toContain('aria-label="Clear the goal: Partner API"');
      const plain = detail(unmet);
      expect(plain).not.toContain('Change the goal');
      expect(plain).not.toContain('Clear the goal');
    });
  });

  describe('the climb line', () => {
    const climb = (over: Partial<ReadinessClimb> = {}): ReadinessClimb => ({
      state: 'climbing', open: true, level: 6, issueKey: null, workKeys: null, place: null, reason: null, leftOpen: null, ...over,
    });
    const gap = [{ ...gapOf(limits), covered: false }];

    it('stands under the head and the board line, with a link to each ticket', () => {
      const board = { key: 'AER-160', title: 'Partner API to TRL 7', stage: 'planned' };
      const html = detail(area('Partner API', 5, { capabilities, goal: goal({ gap, board }), climb: climb({ workKeys: ['AER-4', 'AER-7'] }) }));

      expect(html).toMatch(
        /hatch-readiness-goal__climb">Climbing to TRL 6 with work already on the board:<span> <a href="\/issues\/AER-4"[^>]*>AER-4<\/a><\/span><span>, <a href="\/issues\/AER-7"[^>]*>AER-7<\/a><\/span>\.<\/p>/,
      );
      expect(html.indexOf('On the board as')).toBeLessThan(html.indexOf('hatch-readiness-goal__climb'));
      expect(html.indexOf('hatch-readiness-goal__climb')).toBeLessThan(html.indexOf('The gap:'));
    });

    it('is said of an area whose goal was cleared, and of no area with nothing to say', () => {
      const cleared = area('Billing', 4, { climb: climb({ state: 'at_rest', open: false, level: null, leftOpen: ['AER-3'] }) });

      expect(detail(cleared)).toContain('Not climbing. Still open from the last climb:');
      expect(detail(area('Billing', 4, { climb: climb({ state: 'at_rest', open: false, level: null }) }))).not.toContain('goal__climb');
      expect(detail(unmet)).not.toContain('goal__climb');
    });

    it('takes Put on the board away while the climb is open, and leaves it once it has ended', () => {
      const withClimb = (over: Partial<ReadinessClimb>) => area('Partner API', 5, { capabilities, goal: goal({ gap }), climb: climb(over) });

      expect(detail(withClimb({ state: 'waiting', level: null, place: 1 }), true)).not.toContain('Put on the board');
      expect(detail(withClimb({ state: 'at_rest', level: null }), true)).not.toContain('Put on the board');
      expect(detail(withClimb({ state: 'at_rest', open: false, level: null }), true)).toContain('aria-label="Put on the board: Partner API"');
    });
  });

  describe('putting the gap on the board', () => {
    const covered = (c: ReadinessCapability, is: boolean) => ({ ...gapOf(c), covered: is });
    const withGap = (gap: ReadinessGap[], over: Partial<ReadinessGoal> = {}) =>
      area('Partner API', 5, { capabilities, goal: goal({ gap, ...over }) });
    const open = withGap([covered(sandbox, true), covered(limits, false), covered(live, false)]);
    const settled = withGap([covered(sandbox, true), covered(limits, true), covered(live, true)]);

    it('offers the press, named for its area, to one who may shape and a gap with something behind nothing', () => {
      expect(detail(open, true)).toContain('aria-label="Put on the board: Partner API"');
      expect(detail(open, true)).toMatch(/hatch-readiness-cap-press[^>]*>Put on the board</);
      expect(detail(open)).not.toContain('Put on the board');
    });

    it('offers no press where everything is covered, and says so', () => {
      const html = detail(settled, true);

      expect(html).not.toContain('Put on the board:');
      expect(html).toContain('Everything in the gap has work behind it, so there is nothing more to put on the board.');
      expect(detail(open, true)).not.toContain('Everything in the gap has work behind it');
    });

    it('offers no press and no covered line from a read that does not say what is covered', () => {
      const html = detail(unmet, true);

      expect(html).not.toContain('Put on the board');
      expect(html).not.toContain('Everything in the gap');
    });

    it('says where the goal is on the board, with a link, the title and the stage', () => {
      const board = { key: 'AER-160', title: 'Partner API to TRL 7', stage: 'planned' };
      const html = detail(withGap(open.goal!.gap, { board }), true);

      expect(html).toMatch(/On the board as <a href="\/issues\/AER-160"[^>]*>AER-160<\/a>/);
      expect(html).toContain('Partner API to TRL 7');
      expect(html).toContain('hatch-stage-pill hatch-stage-planned');
      expect(detail(open, true)).not.toContain('On the board as');
    });

    it("ends the row's sentence with the ambition it is on the board as", () => {
      const stopped = area('Partner API', 5, {
        capabilities,
        stops: { level: 6, levelName: 'Shown in a relevant setting', blockers: [{ capabilityId: limits.id, shortName: limits.shortName, state: 'does_not_hold', draft: false }] },
        goal: goal({ board: { key: 'AER-160', title: 'T', stage: 'planned' }, gap: [] }),
      });

      expect(row(stopped)).toContain('On the board as AER-160.');
    });

    describe('the dialog body', () => {
      const body = (a: ReadinessArea, projectKey?: string, error: string | null = null) =>
        renderToStaticMarkup(
          <MemoryRouter>
            <SlotBody area={a} projectKey={projectKey} scopeKeys={[]} now={NOW} error={error} />
          </MemoryRouter>,
        );

      it('says what it files, with the board and the day', () => {
        expect(body(open, 'AER')).toContain("One ambition, Partner API to TRL 7, in the AER board&#x27;s first column, due 30 Jun 2027.");
        expect(body(withGap(open.goal!.gap, { by: null }))).toContain("One ambition, Partner API to TRL 7, in the project&#x27;s first column.");
      });

      it('lists what it carries, then what stays with a link on each, each in gap order', () => {
        const html = body(open, 'AER');
        const carries = html.indexOf('It carries');
        const staying = html.indexOf('Staying where it is');

        expect(carries).toBeGreaterThan(-1);
        expect(staying).toBeGreaterThan(carries);
        expect(html.indexOf('Rate limits')).toBeGreaterThan(carries);
        expect(html.indexOf('Rate limits')).toBeLessThan(html.indexOf('Two partners live'));
        expect(html.indexOf('Two partners live')).toBeLessThan(staying);
        expect(html.indexOf('Partner sandbox')).toBeGreaterThan(staying);
        expect(html).toMatch(/href="\/issues\/AER-152"/);
        expect(html).toContain('The ambition waits for you to start it. Its passes carve the epics and judge each capability until it holds.');
      });

      it('leaves the staying part out when nothing stays, and shows a refusal', () => {
        const all = withGap([covered(limits, false), covered(live, false)]);
        const html = body(all, 'AER', 'Not for a key.');

        expect(html).not.toContain('Staying where it is');
        expect(html).toContain('role="alert"');
        expect(html).toContain('Not for a key.');
        expect(body(open)).not.toContain('role="alert"');
      });
    });
  });

  describe('the form', () => {
    const form = (a: ReadinessArea, g: ReadinessGoal | null, startLevel: number) =>
      renderToStaticMarkup(<GoalForm area={a} levels={levels} goal={g} startLevel={startLevel} onChanged={noop} onClose={noop} />);

    it('offers the levels above the area\'s, opens a change filled and takes a day', () => {
      const html = form(unmet, unmet.goal!, 7);

      expect(html).toContain('aria-label="Change the goal: Partner API"');
      expect(html).toContain('<option value="7" selected="">');
      expect(html).toContain('<option value="6">');
      expect(html).not.toContain('<option value="5">');
      expect(html).toMatch(/type="date"[^>]*value="2027-06-30"|value="2027-06-30"[^>]*type="date"/);
      for (const press of ['Save the goal', 'Cancel the goal']) expect(html).toContain(`aria-label="${press}: Partner API"`);
    });

    it('opens a new one on the level above, with no day', () => {
      const html = form(area('Billing', 4), null, 5);

      expect(html).toContain('aria-label="Set a goal: Billing"');
      expect(html).toContain('<option value="5" selected="">');
      expect(html).not.toContain('<option value="4">');
      expect(html).not.toContain('2027');
    });
  });
});


describe('a project with a ladder', () => {
  /** Level 3 has a name and meaning of its own, level 4 a name only, and Concept is Ideas. */
  const ladderOf = (rename = true): ReadinessLadder => ({
    version: 3,
    stages: [
      { stage: 'Concept', name: rename ? 'Ideas' : 'Concept' },
      { stage: 'Prototype', name: 'Prototype' },
      { stage: 'Beta', name: 'Beta' },
      { stage: 'Live', name: 'Live' },
    ],
    levels: Array.from({ length: 9 }, (_, i) => {
      const n = i + 1;
      return {
        level: n,
        name: rename && n === 3 ? 'Sketched' : rename && n === 4 ? 'Clickable' : NAMES[n],
        meaning: rename && n === 3 ? 'Drawn on paper.' : `What TRL ${n} means.`,
        nameFromLadder: rename && (n === 3 || n === 4),
        meaningFromLadder: rename && n === 3,
        files: 'none',
        design: false,
        preApproved: false,
      };
    }),
  });

  /** A project's areas, each with the stage name the server puts on a row. */
  const named = (project: ReadinessProject, ladder: ReadinessLadder | null): ReadinessProject => ({
    ...project,
    ladder,
    areas: project.areas.map((a) => ({
      ...a,
      stageName: ladder && a.levelStage ? (a.levelStage === 'Concept' ? 'Ideas' : a.levelStage) : undefined,
    })),
  });

  const laddered = named(projectA, ladderOf());
  const one = page(read(laddered));

  it('says Level in the heading, the lead line and the column heads, and gives the heads the ladder\'s names', () => {
    expect(one).toContain('this project’s nine levels');
    expect(one).toContain('How the levels work');
    expect(one).not.toContain('How TRL works');
    expect(one).toContain('on the 1 to 9 scale');
    expect(one).toContain('median <strong>Level 5</strong>');
    expect(one).toContain('hatch-readiness-heads__trl">Level<');
    expect(one).toContain('hatch-readiness-heads__name">Sketched<');
    expect(one).toContain('hatch-readiness-heads__name">Clickable<');
  });

  it('gives a head its meaning on hover, the house\'s where the ladder left it', () => {
    expect(one).toContain('title="Drawn on paper."');
    expect(one).toContain('title="What TRL 5 means."');
  });

  it('names the stage bands and each row\'s stage with the ladder, in the house colours', () => {
    expect(one).toContain('hatch-trl-band hatch-trl-band--concept');
    expect(one).toContain('hatch-trl-band__word">Ideas<');
    expect(one).toContain('hatch-trl-band__range">Level 1 to 3<');
    expect(one).toContain('hatch-readiness-row__stage hatch-readiness-row__stage--concept">Ideas<');
    expect(one).toContain('hatch-readiness-row__stage hatch-readiness-row__stage--prototype">Prototype<');
  });

  it('reads the house words for a stage or level the ladder leaves', () => {
    expect(one).toContain('hatch-trl-band__word">Beta<');
    expect(one).toContain('hatch-readiness-heads__name">Works in a relevant setting<');
  });

  it('says the sentence under a row with Level', () => {
    expect(one).toContain('To Level 6:');
    expect(one).not.toContain('To TRL 6:');
  });

  it('writes About as the project\'s own, with how many levels it renames', () => {
    expect(one).toContain('About Aerial’s levels.');
    expect(one).toContain('These are Aerial’s own levels, 1 to 9. It renames 2 of the nine.');
    expect(one).not.toContain('About TRL');
    expect(one).toContain('<th scope="col">Level</th>');
    expect(one).toContain('<th scope="col">What it means</th>');
    expect(one).toContain('<strong>Level 0, Not yet at level 1.</strong>');
  });

  it('leaves the proof cell empty where the meaning is the ladder\'s, and keeps it where only the name changed', () => {
    const rows = one.split('<tr>').filter((r) => r.includes('hatch-readiness-scale__number'));
    const three = rows.find((r) => r.includes('>Sketched<')) ?? '';
    const four = rows.find((r) => r.includes('>Clickable<')) ?? '';

    expect(three).toContain('hatch-readiness-scale__proof"></td>');
    expect(four).toContain('hatch-readiness-scale__proof">What proves TRL 4.</td>');
  });

  it('says none of the nine for a ladder that renames nothing, and still says Level', () => {
    const html = page(read(named(projectA, ladderOf(false))));

    expect(html).toContain('It renames none of the nine.');
    expect(html).toContain('hatch-readiness-heads__trl">Level<');
    expect(html).toContain('hatch-trl-band__word">Concept<');
  });

  describe('beside another project', () => {
    const two = page(read(laddered, projectB));

    it('reads the shared parts as the house scale', () => {
      expect(two).toContain('on the 1 to 9 TRL scale');
      expect(two).toContain('hatch-readiness-heads__trl">TRL<');
      expect(two).toContain('hatch-trl-band__word">Concept<');
      expect(two).not.toContain('hatch-trl-band__word">Ideas<');
      expect(two).toContain('About TRL.');
      expect(two).toContain('How TRL works');
      expect(two).not.toContain('hatch-readiness-heads__name">Sketched<');
    });

    it('reads each area as its own project does', () => {
      expect(two).toContain('hatch-readiness-row__stage hatch-readiness-row__stage--concept">Ideas<');
      expect(two).toContain('To Level 6:');
      // Bayside has no ladder: its Reports row, at 7, reads Live as it always did.
      expect(two).toContain('hatch-readiness-row__stage hatch-readiness-row__stage--live">Live<');
    });
  });

  describe('an open area', () => {
    const levelsHere = levelsOf(levels, laddered.ladder);
    const open = area('Partner API', 5, {
      stageName: 'Prototype',
      capabilities: [cap({ id: 401, shortName: 'Mockups', level: 3 })],
      goal: { level: 7, levelName: 'Shown in operation', by: null, met: false, pastDate: false, nothingWritten: false, gap: [] },
    });
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessDetail area={open} levels={levelsHere} label="Level" scopeKeys={[]} now={NOW} offsetMinutes={0} id="d" />
      </MemoryRouter>,
    );

    it('heads each level with the ladder\'s name', () => {
      expect(html).toContain('>3 Sketched<');
    });

    it('says Level in the goal and its gap', () => {
      expect(html).toContain('hatch-readiness-goal__level">Level 7<');
      expect(html).toContain('between Level 5 and 7');
    });

    const picker = (n: number) =>
      renderToStaticMarkup(
        <MoveToLevelForm
          area={area('Partner API', 5, { capabilities: [cap({ id: 402, level: n })] })}
          levels={levelsHere}
          capability={cap({ id: 402, shortName: 'Mockups', level: n })}
          onChanged={noop}
          onClose={noop}
        />,
      );

    it('names each level in the picker and says what the chosen one means, with Level', () => {
      const html3 = picker(3);

      expect(html3).toContain('3 · Sketched');
      expect(html3).toContain('Level 3, Ideas.');
      expect(html3).toContain('Drawn on paper.');
    });

    it('leaves out What proves it where the meaning is the ladder\'s, and keeps it where only the name changed', () => {
      expect(picker(3)).not.toContain('What proves it:');
      expect(picker(4)).toContain('What proves it:');
      expect(picker(4)).toContain('Level 4, Prototype.');
    });
  });
});
