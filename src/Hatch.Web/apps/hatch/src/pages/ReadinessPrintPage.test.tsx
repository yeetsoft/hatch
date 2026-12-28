import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { prerender } from 'react-dom/static';
import { MemoryRouter } from 'react-router-dom';
import { ThemeProvider } from '@hatch/ui';
import { App } from '../App';
import type { PrintedReadiness } from '../lib/printedReadiness';
import { narrowRead } from '../lib/readinessNarrow';
import type { ReadinessArea, ReadinessCapability, ReadinessLadder, ReadinessLevel, ReadinessRead } from '../types';
import { PrintedReadinessSheet } from './ReadinessPrintPage';

/* No DOM runner: the sheet is rendered from one object, so which parts each file holds, in what order and in what words
   is checked as text. How it lies on the paper is the driver case's. */

/* The app is imported whole, and reaches the client logger, which reads `window` and more as it loads. Nothing here logs. */
vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

afterEach(() => vi.unstubAllGlobals());

const LEVEL_NAMES = ['Idea', 'Sketch', 'Spike', 'Prototype', 'Works end to end', 'Beta', 'Complete and qualified', 'Launched', 'Proven'];
const LEVELS: ReadinessLevel[] = LEVEL_NAMES.map((name, i) => ({
  level: i + 1,
  name,
  stage: i < 3 ? 'Concept' : i < 5 ? 'Prototype' : i === 5 ? 'Beta' : 'Live',
  meaning: `${name} means something`,
  proof: `${name} is proved by something`,
}));

const cap = (id: number, level: number, over: Partial<ReadinessCapability> = {}): ReadinessCapability => ({
  id,
  shortName: `Capability ${id}`,
  name: null,
  statement: `Statement ${id}`,
  howToTell: `How to tell ${id}`,
  level,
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

const area = (id: number, name: string, over: Partial<ReadinessArea> = {}): ReadinessArea => ({
  id,
  projectId: 1,
  parentId: null,
  name,
  summary: `${name} summary`,
  level: 4,
  levelName: 'Prototype',
  levelStage: 'Prototype',
  stops: null,
  capabilities: [],
  levelThen: 4,
  movedAt: null,
  goal: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
  ...over,
});

const GAP_A = cap(21, 6, { shortName: 'Digest emails', stage: 'building', servedBy: [{ key: 'ALP-12', title: 'Digest epic' }], ambitionKey: 'ALP-9' });
const GAP_B = cap(22, 7, { shortName: 'Quiet hours', ambitionKey: 'ALP-9' });

const AREAS: ReadinessArea[] = [
  area(1, 'Alerts', { level: null, levelName: null, levelStage: null, levelThen: null, summary: 'Heading summary' }),
  area(2, 'Email alerts', {
    parentId: 1,
    level: 5,
    levelThen: 4,
    movedAt: '2026-12-20T09:00:00Z',
    note: 'Waiting on legal',
    noteBy: 'ada',
    noteAt: '2026-12-15T09:00:00Z',
    stops: { level: 6, levelName: 'Beta', blockers: [{ capabilityId: 21, shortName: 'Digest emails', state: 'not_checked', draft: false }] },
    capabilities: [
      cap(20, 5, {
        shortName: 'Alerts send',
        state: 'holds',
        stage: 'delivered',
        newestVerdict: { id: 1, capabilityId: 20, verdict: 'holds', lookedAt: '2026-12-22T09:00:00Z', sha: '3f2a91cdef', author: 'maya', at: '2026-12-22T09:00:00Z' },
      }),
      GAP_A,
      GAP_B,
    ],
    goal: {
      level: 8,
      levelName: 'Launched',
      by: '2027-01-15',
      met: false,
      pastDate: false,
      nothingWritten: false,
      gap: [
        { capabilityId: 21, shortName: 'Digest emails', level: 6, state: 'not_checked', stage: 'building' },
        { capabilityId: 22, shortName: 'Quiet hours', level: 7, state: 'not_checked', stage: 'not_started' },
      ],
      board: { key: 'ALP-160', title: 'Email to launch', stage: 'building' },
    },
  }),
  area(3, 'Push alerts', {
    parentId: 1,
    level: 3,
    levelThen: 3,
    capabilities: [cap(30, 3, { shortName: 'Push sends', stage: 'planned', ambitionKey: 'ALP-77' })],
    goal: {
      level: 5,
      levelName: 'Works end to end',
      by: '2026-12-01',
      met: false,
      pastDate: true,
      nothingWritten: true,
      gap: [{ capabilityId: 30, shortName: 'Push sends', level: 3, state: 'not_checked', stage: 'planned' }],
    },
  }),
  area(4, 'Billing', {
    level: 6,
    levelName: 'Beta',
    levelStage: 'Beta',
    levelThen: 7,
    movedAt: '2026-12-20T09:00:00Z',
    capabilities: [cap(40, 6, { shortName: 'Invoices', state: 'holds', stage: 'delivered' })],
    goal: { level: 6, levelName: 'Beta', by: null, met: true, pastDate: false, nothingWritten: false, gap: [] },
  }),
  area(5, 'Search', { level: 2, levelName: 'Sketch', levelStage: 'Concept', levelThen: 2 }),
];

const READ: ReadinessRead = {
  readAt: '2026-12-22T10:42:00Z',
  since: '2026-12-07T10:00:00Z',
  basis: 'chosen',
  levels: LEVELS,
  stages: [
    { name: 'Concept', from: 1, to: 3, summary: 'On paper' },
    { name: 'Prototype', from: 4, to: 5, summary: 'It runs' },
    { name: 'Beta', from: 6, to: 6, summary: 'People try it' },
    { name: 'Live', from: 7, to: 9, summary: 'In use' },
  ],
  projects: [{ id: 1, key: 'ALP', name: 'Alpha', areas: AREAS }],
} as unknown as ReadinessRead;

const printed = (over: Partial<PrintedReadiness> = {}): PrintedReadiness => ({
  read: READ,
  project: { key: 'ALP', name: 'Alpha', color: '#336699', logo: null },
  written: 'client',
  offsetMinutes: 0,
  ...over,
});

const draw = (over: Partial<PrintedReadiness> = {}) => renderToStaticMarkup(<PrintedReadinessSheet data={printed(over)} />);

/** What a reader would read: the markup with its tags gone, the spaces collapsed. */
const text = (html: string) =>
  html
    .replace(/<!-- -->/g, '')
    .replace(/<[^>]+>/g, ' ')
    .replace(/\s+/g, ' ')
    .replace(/ ([,.:;])/g, '$1')
    .trim();

/** Where each phrase first appears, in the order given: every one is there, and each comes after the one before. */
const inOrder = (read: string, phrases: string[]) => {
  const at = phrases.map((p) => read.indexOf(p));
  expect(at.filter((i) => i < 0), `missing from ${read}`).toEqual([]);
  expect([...at].sort((a, b) => a - b)).toEqual(at);
};

describe('the file for the client', () => {
  const html = draw();
  const read = text(html);

  it('holds its parts in order, About TRL last', () => {
    inOrder(read, [
      'Readiness',
      'Alpha',
      '22 December 2026',
      '4 areas on the 1 to 9 TRL scale',
      'Areas by stage',
      'Since 7 Dec',
      'Goals',
      'What moved since 7 Dec',
      'About TRL',
    ]);
    expect(read.lastIndexOf('What moved')).toBeLessThan(read.indexOf('About TRL'));
  });

  it('names the day the read was made in its lead line, never today', () => {
    expect(read).toContain('read 22 Dec at 10:42');
    expect(read).not.toContain('today');
  });

  it('draws a row for each area, a heading with its name and summary alone', () => {
    expect(read).toContain('Email alerts');
    expect(read).toContain('Heading summary');
    expect(html.match(/hatch-readiness-row--heading/g)).toHaveLength(1);
  });

  it('says what moved on the row, and a dash where nothing did', () => {
    expect(html).toContain('▲ from 4');
    expect(html).toContain('▼ from 7');
    expect(html).toContain('–');
  });

  it('says in words that a goal is met or past its date, over its bar', () => {
    expect(read).toContain('Goal · 15 Jan');
    expect(read).toContain('Goal · 1 Dec · past its date');
    expect(read).toContain('Goal · met');
  });

  it('writes each goal in a block, with the gap under an unmet one', () => {
    expect(read).toContain('Alerts › Email alerts');
    expect(read).toContain('TRL 8 Launched by 15 Jan 2027');
    expect(read).toContain('TRL 6 Beta · met');
    expect(read).toContain('TRL 5 Works end to end by 1 Dec 2026 · past its date');
    expect(read).toContain('6 Digest emails In flight · being built');
    expect(read).toContain('7 Quiet hours Not started · not started');
    expect(read).toContain('3 Push sends In flight · planned');
  });

  it('lists no gap under a met goal, and adds the nothing-written sentence where it applies', () => {
    const goals = read.slice(read.indexOf('Goals'), read.indexOf('What moved'));
    const billing = goals.slice(goals.indexOf('TRL 6 Beta'));

    expect(billing).not.toContain('Invoices');
    expect(read).toContain('Nothing is written at TRL 5 or above. A goal cannot be met until something is.');
    expect(read.match(/Nothing is written at/g)).toHaveLength(1);
  });

  it('says what moved since the day it was asked from', () => {
    expect(read).toContain('Alerts › Email alerts rose from 4 to 5 on 20 Dec');
    expect(read).toContain('Billing fell from 7 to 6 on 20 Dec');
  });

  it('puts About TRL on a sheet of its own, last, with the stages and the levels', () => {
    const next = html.indexOf('hatch-paper__page hatch-paper__page--next');

    expect(next).toBeGreaterThan(0);
    expect(html.indexOf('About TRL')).toBeGreaterThan(next);
    expect(html.indexOf('What moved')).toBeLessThan(next);
    expect(html.slice(next)).toContain('Concept');
    expect(html.slice(next)).toContain('It runs');
    expect(html.slice(next)).toContain('Complete and qualified');
    expect(html.slice(next)).toContain('Works end to end is proved by something');
    expect(html.slice(next)).not.toContain('<details');
    expect(html.slice(next)).not.toContain('TRL 0');
  });

  it('holds no dot, sentence, note, key, person, sha or control', () => {
    expect(html).not.toContain('hatch-trl-dot');
    expect(html).not.toContain('hatch-readiness-row__sentence');
    expect(html).not.toContain('hatch-readiness-row__note');
    expect(html).not.toContain('hatch-readiness-legend');
    expect(html).not.toMatch(/<button|<a[ >]|<input|<details|<summary/);
    for (const word of ['ALP-', 'ada', 'maya', '3f2a91c', 'Waiting on legal', 'On the board as', 'To TRL 6', 'Capabilities', 'Statement']) {
      expect(read, word).not.toContain(word);
    }
  });

  it('draws nothing to press, no tooltip and no open detail', () => {
    expect(html).not.toContain('aria-expanded');
    expect(html).not.toContain('data-tip');
    expect(html).not.toContain('hatch-readiness-detail"');
    expect(html).not.toContain('hatch-readiness-scale');
    expect(html).not.toMatch(/hatch-readiness-heads__level" title/);
  });

  it('takes the client where the address names no one', () => {
    expect(draw({ written: 'client' })).toBe(html);
  });
});

describe('the file for the team', () => {
  const html = draw({ written: 'team' });
  const read = text(html);

  it('holds the parts of the client file, and adds the Capabilities after What moved', () => {
    inOrder(read, [
      'Readiness',
      'Areas by stage',
      'Goals',
      'What moved since 7 Dec',
      'Capabilities',
      'About TRL',
    ]);
    expect(read.indexOf('Capabilities', read.indexOf('What moved'))).toBeGreaterThan(read.indexOf('What moved'));
  });

  it('draws the dots as plain marks, and the legend under the chart', () => {
    expect(html).toContain('hatch-trl-dot--holds');
    expect(html).toContain('hatch-readiness-dot--paper');
    expect(html).toContain('hatch-readiness-legend');
    expect(html.indexOf('hatch-readiness-legend')).toBeGreaterThan(html.lastIndexOf('hatch-readiness-row__line'));
    expect(html).not.toMatch(/<button|<a[ >]|<input|<details|<summary/);
    expect(html).not.toContain('data-tip');
  });

  it('draws the sentence under a row, then its note with who wrote it and when', () => {
    expect(read).toContain('To TRL 6: Digest emails is being built. On the board as ALP-160.');
    expect(read).toContain('ada, 15 Dec: Waiting on legal');
  });

  it('puts the keys of the epics serving a gap capability beside it, else its ambition\'s', () => {
    expect(read).toContain('Digest emails In flight · being built · ALP-12');
    expect(read).toContain('Quiet hours Not started · not started · ALP-9');
    expect(read).toContain('Push sends In flight · planned · ALP-77');
  });

  it('ends a goal where an ambition drives it, with the board sentence', () => {
    expect(read).toContain('On the board as ALP-160');
    expect(read.match(/On the board as/g)).toHaveLength(2);
  });

  it('lists every capability behind a level, highest first, with its words and keys as text', () => {
    const part = read.slice(read.indexOf('Capabilities', read.indexOf('What moved')), read.indexOf('About TRL'));

    inOrder(part, ['Alerts › Email alerts', '7 Complete and qualified', 'Quiet hours', '6 Beta', 'Digest emails', '5 Works end to end', 'Alerts send']);
    expect(part).toContain('Statement 22');
    expect(part).toContain('How to tell 22');
    expect(part).toContain('Not checked yet');
    expect(part).toContain('Holds, maya, 22 Dec, 3f2a91c');
    expect(part).toContain('Ambition ALP-9 · Epic ALP-12');
    expect(part).not.toContain('today');
    expect(part).not.toContain('Nothing is written at');
  });

  it('says so for an area with nothing written, and draws none for a heading', () => {
    const part = read.slice(read.indexOf('Capabilities', read.indexOf('What moved')), read.indexOf('About TRL'));

    expect(part).toContain('Search Nothing is written on it.');
    expect(part).not.toContain('Heading summary');
    expect(part.match(/Alerts(?! ›| send)/g) ?? []).toEqual([]);
  });
});

describe('a draft on the sheets', () => {
  /* One capability above Email alerts' goal that a key placed and nobody has agreed to. */
  const read: ReadinessRead = {
    ...READ,
    projects: READ.projects.map((project) => ({
      ...project,
      areas: project.areas.map((a) =>
        a.id === 2 ? { ...a, capabilities: [...a.capabilities, cap(23, 9, { shortName: 'Sends itself', draft: true })] } : a,
      ),
    })),
  };

  it('marks it once in the team\'s file, beside its state', () => {
    const html = draw({ read, written: 'team' });

    expect(html.match(/hatch-readiness-detail__cap-draft/g)).toHaveLength(1);
    expect(text(html)).toContain('Sends itself Not started Draft');
  });

  it('never names it, or says the word, in the client\'s file', () => {
    const html = draw({ read });

    expect(html).not.toContain('Sends itself');
    expect(text(html).toLowerCase()).not.toContain('draft');
  });
});

describe('proposals', () => {
  const proposals = [
    { id: 9, title: 'An idea not for paper', sourceKind: 'person' as const, source: 'Ada', asked: 1, createdAt: '2026-12-10T09:00:00Z', agents: { yes: 1, yesDesign: 0, no: 0 }, level: 2, levelName: 'Sketch' },
  ];
  const read = { ...READ, projects: READ.projects.map((p) => ({ ...p, proposals, proposalsMore: 5 })) };

  it.each(['client', 'team'] as const)('are on no sheet of the %s file', (written) => {
    const html = draw({ read, written });

    expect(html).not.toContain('An idea not for paper');
    expect(html).not.toContain('hatch-readiness-proposal');
    expect(html).not.toContain('more on the Pitches page');
  });
});

describe('what is left out', () => {
  const narrowed = (leaveOut: number[], written: 'client' | 'team') => {
    const read = text(draw({ read: narrowRead(READ, leaveOut), written }));
    return read;
  };

  it('leaves out a top-level area with its row, goal, movement and capabilities, and those of every area under it', () => {
    const read = narrowed([1], 'team');

    for (const word of ['Alerts', 'Email alerts', 'Push alerts', 'Digest emails', 'ALP-160', 'ALP-77']) {
      expect(read, word).not.toContain(word);
    }
    expect(read).toContain('Billing');
    expect(read).toContain('Billing fell from 7 to 6 on 20 Dec');
  });

  it('counts only the areas drawn in the lead line and the bands', () => {
    const all = text(draw());
    const fewer = narrowed([1], 'client');

    expect(all).toContain('4 areas on the 1 to 9 TRL scale');
    expect(all).toContain('3 goals, 1 past its date');
    expect(fewer).toContain('2 areas on the 1 to 9 TRL scale');
    expect(fewer).toContain('1 goal ·');
    expect(fewer).not.toContain('past its date');
  });

  it('says no area moved where none is left that did', () => {
    expect(narrowed([1, 4], 'client')).toContain('No area moved since 7 Dec');
  });

  it('leaves out the Goals part where no goal is left', () => {
    expect(narrowed([1, 4], 'client')).not.toContain('Goals');
  });
});

describe('the reader\'s days', () => {
  it('follows the offset in the masthead, the lead line, the moves and the verdicts', () => {
    const read = text(draw({ written: 'team', offsetMinutes: 15 * 60 }));

    expect(read).toContain('23 December 2026');
    expect(read).toContain('read 23 Dec at 01:42');
    expect(read).toContain('Holds, maya, 23 Dec, 3f2a91c');
    expect(read).toContain('rose from 4 to 5 on 21 Dec');
  });
});

describe('the ready mark', () => {
  it('is left for the sheet to set once everything has drawn', () => {
    expect(draw()).not.toContain('data-ready');
    expect(draw()).toContain('aria-label="Readiness"');
  });
});

describe('the address', () => {
  /* The page is a lazy chunk (lazyPages.ts): `prerender` waits for it. */
  const at = async (address: string) => {
    const { prelude } = await prerender(
      <ThemeProvider>
        <MemoryRouter initialEntries={[address]}>
          <App />
        </MemoryRouter>
      </ThemeProvider>,
    );
    return await new Response(prelude).text();
  };

  it('draws the injected read alone, makes no request and has none of the app around it', async () => {
    const fetched = vi.fn();
    vi.stubGlobal('fetch', fetched);
    vi.stubGlobal('window', { __hatchReadiness: printed(), matchMedia: () => ({ matches: false }) });
    const html = await at('/readiness/print');

    expect(html).toContain('hatch-paper');
    expect(text(html)).toContain('What moved since 7 Dec');
    expect(html).not.toContain('hatch-topbar');
    expect(html).not.toContain('hatch-app');
    expect(fetched).not.toHaveBeenCalled();
  });
});


describe('the files for a project with a ladder', () => {
  /* Level 6 is named and given a meaning of the ladder's own, level 7 only renamed; Concept is Ideas. The fixture's scale
     has no level 0, so the ladder's levels run 1 to 9 as the server sends them. */
  const ladder: ReadinessLadder = {
    version: 4,
    stages: [
      { stage: 'Concept', name: 'Ideas' },
      { stage: 'Prototype', name: 'Prototype' },
      { stage: 'Beta', name: 'Beta' },
      { stage: 'Live', name: 'Live' },
    ],
    levels: LEVELS.map((l) => ({
      level: l.level,
      name: l.level === 6 ? 'Trial run' : l.level === 7 ? 'Out the door' : l.name,
      meaning: l.level === 6 ? 'People outside the team use it.' : l.meaning,
      nameFromLadder: l.level === 6 || l.level === 7,
      meaningFromLadder: l.level === 6,
      files: 'none',
      design: false,
      preApproved: false,
    })),
  };

  const withLadder = (written: 'client' | 'team') => {
    const project = { ...READ.projects[0], ladder };
    const areas = project.areas.map((a) => ({
      ...a,
      levelName: a.level === 6 ? 'Trial run' : a.levelName,
      stageName: a.levelStage === 'Concept' ? 'Ideas' : a.levelStage,
      goal: a.goal && a.goal.level === 8 ? { ...a.goal, levelName: 'Complete and qualified' } : a.goal,
    }));
    return draw({ written, read: { ...READ, projects: [{ ...project, areas }] } as ReadinessRead });
  };

  describe('the client file', () => {
    const html = withLadder('client');
    const read = text(html);

    it('says Level in the lead line, and calls the scale the project\'s', () => {
      expect(read).toContain('4 areas on the 1 to 9 scale');
      expect(read).toMatch(/median Level \d/);
      expect(read).not.toContain('TRL');
    });

    it('names the bands and each row\'s stage by the ladder', () => {
      expect(html).toContain('hatch-trl-band__word">Ideas<');
      expect(html).toContain('hatch-readiness-row__stage hatch-readiness-row__stage--concept">Ideas<');
    });

    it('says Level in each goal line', () => {
      expect(read).toContain('Level 8 Complete and qualified by 15 Jan 2027');
      expect(read).toContain('Level 5 Works end to end by 1 Dec 2026');
    });

    it('ends with About the project\'s own levels, with no TRL and each level\'s own words', () => {
      inOrder(read, ['What moved since 7 Dec', 'About Alpha’s levels', 'These are Alpha’s own levels, 1 to 9. It renames 2 of the nine.']);
      expect(read).not.toContain('About TRL');
      expect(read).toContain('6 Trial run Beta');
      expect(read).toContain('People outside the team use it.');
    });

    it('prints no proof line under a meaning that is the ladder\'s, and one under a name that only changed', () => {
      expect(read).not.toContain('Trial run is proved by something');
      expect(read).toContain('Complete and qualified means something');
      expect(read).toContain('Complete and qualified is proved by something');
    });

    it('lists a renamed stage with no house summary, and a stage it left with its summary', () => {
      expect(read).toContain('Ideas 1 to 3.');
      expect(read).not.toContain('On paper');
      expect(read).toContain('Prototype 4 and 5. It runs');
    });
  });

  describe('the team file', () => {
    const html = withLadder('team');
    const read = text(html);

    it('says Level in the sentences and the goal lines', () => {
      expect(read).toContain('To Level 6:');
      expect(read).toContain('Level 8 Complete and qualified by 15 Jan 2027');
      expect(read).not.toContain('TRL');
    });

    it('heads each level of the capabilities with the ladder\'s name', () => {
      expect(html).toContain('6 Trial run');
    });
  });

  it('reads as the house scale with no ladder', () => {
    const read = text(draw());

    expect(read).toContain('About TRL');
    expect(read).toContain('4 areas on the 1 to 9 TRL scale');
  });
});
