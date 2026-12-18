import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { ReadinessBody, ReadinessFailed } from './ReadinessPage';
import { ReadinessDetail } from '../components/ReadinessDetail';
import type {
  CapabilityVerdict,
  Project,
  ReadinessArea,
  ReadinessCapability,
  ReadinessLevel,
  ReadinessProject,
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
      { capabilityId: partner.id, shortName: partner.shortName, state: 'not_checked' },
      { capabilityId: limits.id, shortName: limits.shortName, state: 'does_not_hold' },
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
    expect(html).toContain('<h1>Readiness</h1>');
    expect(html).toMatch(/<a href="#about-trl"[^>]*>How TRL works<\/a>/);
  });

  it('carries its own class, for the print rules to hang on', () => {
    expect(html).toMatch(/<div class="hatch-page hatch-readiness-page">/);
  });

  it('draws the column heads with each level\'s meaning as its title', () => {
    expect(html).toContain('title="What TRL 4 means."');
    expect(html).toContain('hatch-readiness-heads__name">Works in the lab<');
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
  it('says so in a sentence naming the route that adds one', () => {
    const html = page(read({ id: 3, key: 'NEW', name: 'Newcomer', areas: [] }));
    expect(html).toContain('Newcomer has no areas yet.');
    expect(html).toContain('POST /api/projects/3/areas');
  });
});

describe('the read failing', () => {
  const html = renderToStaticMarkup(
    <MemoryRouter>
      <ReadinessFailed error="the server said no" onRetry={() => {}} />
    </MemoryRouter>,
  );

  it('keeps the header and says what failed, with a way to try again', () => {
    expect(html).toContain('<h1>Readiness</h1>');
    expect(html).toContain('Readiness could not be read: the server said no');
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
      <ReadinessDetail area={detailArea} levels={levels} scopeKeys={[]} now={NOW} id="readiness-detail-x" />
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
        <ReadinessDetail area={heading} levels={levels} scopeKeys={[]} now={NOW} id="readiness-detail-heading" />
      </MemoryRouter>,
    );
    expect(html).toContain('Nothing is written on it.');
  });
});
