/* The readiness read: where each area of the sample project stands on the
   Technology Readiness Level scale. The areas are written here, as the sample
   writes its issues, and each one's level and what stops the next is worked out
   from its capabilities the way the server works them out: a level is the highest
   one with everything at or below it holding. The scale's words are the
   server's, carried across unchanged. */

import type {
  Area,
  ProjectEvent,
  ReadinessArea,
  ReadinessAreaList,
  ReadinessAreaPage,
  ReadinessAreaRow,
  ReadinessRowDraft,
  ReadinessCapability,
  ReadinessGoal,
  ReadinessLevel,
  ReadinessProject,
  ReadinessRead,
  ReadinessStage,
  ReadinessVerdict,
} from '../../../types';
import { countOf, numbersOf } from '../filters';
import { badRequest, get, json, notFound, write, type Route } from '../router';
import type { DemoState } from '../state';

const DAY = 86_400_000;

const LEVELS: ReadinessLevel[] = [
  { level: 0, name: 'Not yet at level 1', stage: 'Concept', meaning: '', proof: '' },
  {
    level: 1,
    name: 'Basic principles',
    stage: 'Concept',
    meaning: 'A need is noticed and the idea behind meeting it is understood. Nothing is designed.',
    proof: 'Written research or notes behind the idea.',
  },
  {
    level: 2,
    name: 'Concept',
    stage: 'Concept',
    meaning:
      'How it would work is written down, as a design note or as capabilities with a way to check each. Nothing is built.',
    proof: 'A written concept that says whether it is feasible and what it is worth.',
  },
  {
    level: 3,
    name: 'Proof of concept',
    stage: 'Concept',
    meaning: 'A spike shows the hard part works, on its own, outside the product, against a fake or a single real call.',
    proof: 'Results that confirm the key prediction.',
  },
  {
    level: 4,
    name: 'Works in the lab',
    stage: 'Prototype',
    meaning:
      'The parts are built into the product and work together, passing automated tests against fakes or scripted services. The real setting is defined.',
    proof: 'Passing tests against simulated services, and a definition of the real setting.',
  },
  {
    level: 5,
    name: 'Works in a relevant setting',
    stage: 'Prototype',
    meaning:
      'It runs end to end against real outside services and real data in a deployed test setting. Accuracy and cost at scale are not yet measured.',
    proof: 'Results in realistic conditions, and what scaling up needs.',
  },
  {
    level: 6,
    name: 'Shown in a relevant setting',
    stage: 'Beta',
    meaning:
      'Shown at full scale on real data in a setting like production, with known gaps in integration, automation or quality.',
    proof: 'Full-scale results that match what was predicted.',
  },
  {
    level: 7,
    name: 'Shown in operation',
    stage: 'Live',
    meaning:
      'Runs in production for real users, wired into the live system and unattended, with most bugs removed. Access may still be limited.',
    proof: 'Results from real operation.',
  },
  {
    level: 8,
    name: 'Complete and qualified',
    stage: 'Live',
    meaning:
      'Hardened and open to everyone it is for: security review, recovery drills, monitoring and documentation complete, acceptance passed.',
    proof: 'Verification results and a formal sign-off.',
  },
  {
    level: 9,
    name: 'Proven in operation',
    stage: 'Live',
    meaning: 'Has run at scale over time, with support in place and a track record behind it.',
    proof: 'A record of successful operation over time.',
  },
];

const STAGES: ReadinessStage[] = [
  { name: 'Concept', from: 1, to: 3, summary: 'An idea, or an early prototype outside the product.' },
  { name: 'Prototype', from: 4, to: 5, summary: 'Built into the product and works, not yet proven at scale.' },
  { name: 'Beta', from: 6, to: 6, summary: 'Works at full scale on real data, not yet hardened.' },
  { name: 'Live', from: 7, to: 9, summary: 'Proven in production.' },
];

/** One capability as the sample writes it: what it is, where it sits, and what has been said of it. */
interface Seed {
  name: string;
  level: number;
  state: ReadinessVerdict;
  /** delivered, not_started, planned, building or in_review. */
  stage?: string;
  waits?: boolean;
  /** Days ago it stopped holding, for one that held and no longer does. */
  stoppedDaysAgo?: number;
  epic?: [key: string, title: string];
  /** A key placed it and nobody has agreed to it yet. Written only above its area's goal, or where it has none. */
  draft?: boolean;
}

interface AreaSeed {
  name: string;
  summary: string | null;
  /** The name of the area above, or null at the top. */
  under: string | null;
  /** Null for a heading: an area with areas under it and nothing of its own. */
  caps: Seed[] | null;
  /** The area's goal: its level, and the days from today it is wanted by - negative once that day has gone by. */
  goal?: { level: number; inDays: number };
  /** Its next levels have been asked for and wait to be filed. */
  asked?: boolean;
}

const hold = (name: string, level: number): Seed => ({ name, level, state: 'holds' });

/** The areas in the order a person gave them: each top-level area, then the ones under it. */
const AREAS: AreaSeed[] = [
  {
    name: 'Ordering',
    summary: 'A drink ordered from the table',
    under: null,
    goal: { level: 6, inDays: 40 },
    caps: [
      hold('The order flow is written down', 2),
      hold('A table code starts an order', 3),
      hold('The menu list passes its tests', 4),
      hold('An order reaches the barista on the real screen', 5),
      { name: 'Orders hold up at a full lunch rush', level: 6, state: 'not_checked', stage: 'building', epic: ['CAFE-12', 'Barista screen'] },
      { name: 'Allergens show on each drink', level: 6, state: 'does_not_hold' },
    ],
  },
  {
    name: 'Paying with a credit',
    summary: 'A station credit pays for the order',
    under: 'Ordering',
    caps: [
      hold('A credit is read from the pass', 3),
      hold('A credit is taken off in the test setting', 4),
      { name: 'A real credit is taken off', level: 5, state: 'does_not_hold', stage: 'planned', waits: true, epic: ['CAFE-2', 'Order from the table'] },
      { name: 'A refund returns the credit', level: 5, state: 'cannot_tell' },
      { name: 'A receipt is sent for each credit', level: 6, state: 'not_checked', draft: true },
      { name: 'A receipt can be sent again', level: 6, state: 'not_checked', draft: true },
      { name: 'A credit is shared between two tables', level: 7, state: 'not_checked', draft: true },
    ],
  },
  {
    name: 'Barista screen',
    summary: 'Every placed order, in the order it came',
    under: 'Ordering',
    goal: { level: 7, inDays: 20 },
    caps: [hold('A placed order appears at once', 4), hold('An order is marked made', 5), hold('The screen runs unattended all day', 7)],
  },
  {
    name: 'Menus',
    summary: 'What is on offer this season',
    under: null,
    goal: { level: 8, inDays: -12 },
    asked: true,
    caps: [
      hold('A menu is a list of drinks', 2),
      hold('A drink has a price and a photo', 4),
      hold('A new season is swapped in with no visit', 6),
      { name: 'The seasonal swap runs on its own', level: 7, state: 'does_not_hold', stoppedDaysAgo: 6, stage: 'in_review', epic: ['CAFE-18', 'Seasonal menus'] },
    ],
  },
  { name: 'Station operations', summary: 'What the café does outside opening hours', under: null, caps: null },
  {
    name: 'Opening checks',
    summary: 'The counter is ready before the doors open',
    under: 'Station operations',
    caps: [hold('The checks are written down', 2), { name: 'One person completes them in ten minutes', level: 3, state: 'not_checked' }],
  },
  { name: 'Loyalty stamps', summary: 'A stamp for every tenth drink', under: 'Station operations', caps: [] },
  {
    name: 'Accessibility',
    summary: 'Everyone can order and pay',
    under: null,
    caps: [hold('Every screen is checked against the guidelines', 9)],
  },
];

/** Each area's id, by name, in the order the sample gives them - the server's own id, which the events route
    needs to agree with the read's. */
const AREA_IDS = new Map<string, number>(AREAS.map((a, i) => [a.name, i + 1]));

const idOf = (name: string): number => {
  const id = AREA_IDS.get(name);
  if (id === undefined) throw new Error(`The sample has no area named ${name}.`);
  return id;
};

/** Each capability's id, by its area and its own name, in the order the sample gives them - so an event naming a
    capability can be built against the same id the read answers. */
const CAP_IDS = new Map<string, number>();
{
  let capId = 1;
  for (const seed of AREAS) for (const c of seed.caps ?? []) CAP_IDS.set(`${seed.name}::${c.name}`, capId++);
}

const capIdOf = (areaName: string, capName: string): number => {
  const id = CAP_IDS.get(`${areaName}::${capName}`);
  if (id === undefined) throw new Error(`The sample has no capability named ${capName} in ${areaName}.`);
  return id;
};

/** What has happened to an area, newest first - a handful of sample events for the areas with something to show,
    and one `area_added` for the rest, so every sample area opens to some history. */
function sampleEvents(areaId: number, projectId: number, now: number): ProjectEvent[] {
  const name = [...AREA_IDS.entries()].find(([, id]) => id === areaId)?.[0];
  if (name === undefined) return [];

  const DAY_AGO = (days: number) => new Date(now - days * DAY).toISOString();
  const added = (id: number): ProjectEvent => ({
    id,
    projectId,
    areaId,
    capabilityId: null,
    actor: 'maya',
    kind: 'area_added',
    payload: { id: areaId, name, summary: null, parentId: null, position: areaId },
    at: DAY_AGO(60),
  });

  /* A level change is read from the level history, so it has no event of its own: a negative id, as the server's. */
  const levelChanged = (id: number): ProjectEvent => {
    const { from, to, daysAgo } = MOVES[name];
    return {
      id: -id,
      projectId,
      areaId,
      capabilityId: null,
      actor: 'board',
      kind: 'level_changed',
      payload: { from, to, cause: 'verdict' },
      at: DAY_AGO(daysAgo),
    };
  };

  if (name === 'Menus') return [levelChanged(2), added(areaId * 10)];

  if (name === 'Ordering') {
    const rush = capIdOf('Ordering', 'Orders hold up at a full lunch rush');
    const allergens = capIdOf('Ordering', 'Allergens show on each drink');
    return [
      {
        id: 4,
        projectId,
        areaId,
        capabilityId: allergens,
        actor: 'maya',
        kind: 'capability_judged',
        payload: { id: allergens, position: null, verdict: 'does_not_hold', sha: '3f2a91cdef', author: 'maya' },
        at: DAY_AGO(1),
      },
      {
        id: 3,
        projectId,
        areaId,
        capabilityId: rush,
        actor: 'cron',
        kind: 'capability_added',
        payload: { id: rush, position: null, statement: 'Orders hold up at a full lunch rush.', howToTell: 'The check passes against the trunk.', name: 'Orders hold up at a full lunch rush', areaId, level: 6 },
        at: DAY_AGO(5),
      },
      levelChanged(1),
      {
        id: 2,
        projectId,
        areaId,
        capabilityId: null,
        actor: 'maya',
        kind: 'area_renamed',
        payload: { id: areaId, from: { name: 'Order flow', summary: null }, to: { name: 'Ordering', summary: 'A drink ordered from the table' } },
        at: DAY_AGO(20),
      },
      added(1),
    ];
  }

  return [added(areaId * 10)];
}

/** An area's goal as the server reads it: met at or above its level; past its day when unmet and the day is before
    today in UTC; the gap the area's own capabilities that do not hold, above its level and up to the goal, by level;
    nothing written where no capability but a draft sits at the goal's level or above. */
function goalOf(goal: { level: number; inDays: number }, level: number, capabilities: ReadinessCapability[], now: number): ReadinessGoal {
  const by = new Date(now + goal.inDays * DAY).toISOString().slice(0, 10);
  const met = level >= goal.level;

  return {
    level: goal.level,
    levelName: LEVELS[goal.level].name,
    by,
    met,
    pastDate: !met && by < new Date(now).toISOString().slice(0, 10),
    nothingWritten: !capabilities.some((c) => c.level >= goal.level && !c.draft),
    gap: capabilities
      .filter((c) => c.state !== 'holds' && c.level > level && c.level <= goal.level)
      .sort((a, b) => a.level - b.level || a.id - b.id)
      .map((c) => ({ capabilityId: c.id, shortName: c.shortName, level: c.level, state: c.state, stage: c.stage })),
  };
}

/** The areas whose level has moved: the level each stood at before, and how many days ago it changed. Every other
    area with a level has stood where it is. */
const MOVES: Record<string, { from: number; to: number; daysAgo: number }> = {
  Ordering: { from: 4, to: 5, daysAgo: 5 },
  Menus: { from: 7, to: 6, daysAgo: 6 },
};

/** The sample's one project. A read narrowed to a project that is not it has no areas to show. */
export const routes: Route[] = [
  get('/api/areas/:id/events', ({ params, state }) => json(sampleEvents(Number(params.id), state.project.id, state.now.getTime()))),

  write('PUT', '/api/me/visits/readiness', ({ state }) => json({ page: 'readiness', visitedAt: state.now.toISOString() })),

  /* The areas of the sample project in the order they wait, for the order a bulk press sends back. */
  get('/api/projects/:id/areas', ({ state, params }) => {
    if (params.id !== String(state.project.id)) return notFound(`There is no project ${params.id}.`);
    const read = readinessOf(state, [], null);
    const rows = read.projects.flatMap((p) => p.areas);
    const areas: Area[] = rows.map((a, i) => ({
      id: a.id,
      projectId: state.project.id,
      parentId: a.parentId,
      position: i + 1,
      name: a.name,
      fullName: a.name,
      summary: a.summary,
      goalLevel: a.goal?.level ?? null,
      goalBy: a.goal?.by ?? null,
      capabilitiesByLevel: Array.from({ length: 9 }, () => 0),
      createdBy: 'demo',
      createdAt: state.now.toISOString(),
      updatedAt: state.now.toISOString(),
      note: a.note,
      noteBy: a.noteBy,
      noteAt: a.noteAt,
    }));
    return json(areas);
  }),

  get('/api/readiness', ({ state, query }) => json(readinessOf(state, numbersOf(query, 'projectId'), query.get('since')))),

  // The sample posts no number on any area.
  get('/api/areas/:id/numbers', () => json([])),

  get('/api/readiness/areas/:id', ({ params, state }) => {
    const page = pageOf(readinessOf(state, [], null), Number(params.id));
    return page === null ? notFound('There is no such area.') : json(page);
  }),

  get('/api/readiness/areas', ({ state, query }) => {
    const refusal = refusalOf(query);
    if (refusal !== null) return badRequest(refusal);

    const read = readinessOf(state, numbersOf(query, 'projectId'), null);
    const filters = new Set(query.getAll('filter').map((f) => f.trim().toLowerCase()));
    const search = (query.get('search') ?? '').trim().toLowerCase();

    const items = read.projects
      .flatMap((p) => p.areas.map((area) => ({ area, row: rowOf(area, p, state.now.getTime()) })))
      .map((item, index): Item => ({ ...item, index }));
    /* A waiting pitch belongs to no area until a yes, so asking for areas with a proposal is asking for the proposals. */
    const matched = filters.has('has-proposal') ? [] : items.filter((item) => matches(item, filters, search));
    const ordered = sorted(matched, (query.get('order') ?? 'name').toLowerCase(), query.get('desc')?.toLowerCase() === 'true');

    const offset = countOf(query, 'offset', 0);
    const shown = ordered.slice(offset, offset + countOf(query, 'limit', 50)).map((item) => item.row);
    const proposals = read.projects.flatMap((p) =>
      (p.proposals ?? []).map((pitch): ReadinessAreaRow => ({
        kind: 'proposal',
        id: pitch.id,
        projectKey: p.key,
        name: pitch.title,
        level: pitch.level,
        levelName: pitch.levelName,
        proposal: {
          sourceKind: pitch.sourceKind,
          source: pitch.source,
          asked: pitch.asked,
          createdAt: pitch.createdAt,
          agents: pitch.agents ?? { yes: 0, yesDesign: 0, no: 0 },
        },
      })),
    );
    const listed = new Set([...shown, ...proposals].map((r) => r.projectKey));
    const page: ReadinessAreaList = {
      readAt: read.readAt,
      total: ordered.length,
      rows: shown,
      proposals,
      // The sample project has no ladder, so it carries no limit and no costs.
      projects: read.projects.filter((p) => listed.has(p.key)).map(({ id, key }) => ({ id, key })),
    };
    return json(page);
  }),
];

/** One area's page from the chart's read, the way the server makes one, or null for an area the sample does not hold.
    The sample makes no area from a pitch and keeps no cost. */
function pageOf(read: ReadinessRead, id: number): ReadinessAreaPage | null {
  for (const project of read.projects) {
    const area = project.areas.find((a) => a.id === id);
    if (area === undefined) continue;
    const above = project.areas.find((a) => a.id === area.parentId);
    return { readAt: read.readAt, levels: read.levels, stages: read.stages, area, project, path: above ? [above.name] : [] };
  }
  return null;
}

const FILTERS = ['waiting-on-person', 'climbing', 'waiting-to-climb', 'at-rest', 'has-proposal', 'started-by-agent', 'much-used-at-rest'];
const ORDERS = ['name', 'level', 'goal', 'cost', 'moved'];

/** The sentence the server refuses the arguments with, or null where they are good. */
function refusalOf(query: URLSearchParams): string | null {
  const filters = query.getAll('filter').map((f) => f.toLowerCase());
  const unknown = filters.find((f) => !FILTERS.includes(f));
  if (unknown !== undefined) return `filter '${unknown}' is not one of: ${FILTERS.join(', ')}`;
  if (filters.includes('much-used-at-rest') && !(query.get('used') ?? '').trim()) {
    return 'filter much-used-at-rest needs used, the name of the number that counts as use';
  }
  const order = query.get('order');
  if (order !== null && !ORDERS.includes(order.toLowerCase())) return `order '${order}' is not one of: ${ORDERS.join(', ')}`;
  return null;
}

/** One area's row and its place in the chart's order. */
interface Item {
  area: ReadinessArea;
  row: ReadinessAreaRow;
  index: number;
}

function matches({ area, row }: Item, filters: Set<string>, search: string): boolean {
  const state = row.climb?.state;
  const atRest = area.level !== null && (!area.climb || area.climb.state === 'at_rest');

  if (filters.has('waiting-on-person') && !row.waitsOn) return false;
  if (filters.has('climbing') && state !== 'climbing') return false;
  if (filters.has('waiting-to-climb') && state !== 'waiting') return false;
  if (filters.has('at-rest') && !atRest) return false;
  if (filters.has('started-by-agent') && !row.startedByAgent) return false;
  /* Much used is read from a number, and no area of the sample holds one. */
  if (filters.has('much-used-at-rest')) return false;

  return !search || [row.name, ...(row.path ?? [])].some((name) => name.toLowerCase().includes(search));
}

/** `name` is the chart's order. The others put a row with nothing to compare last, whichever way they run. */
function sorted(items: Item[], order: string, desc: boolean): Item[] {
  if (order === 'name') return [...items].sort((a, b) => (desc ? b.index - a.index : a.index - b.index));

  const key = ({ row }: Item): number | null => {
    if (order === 'level') return row.level ?? null;
    if (order === 'goal') return row.goal?.level ?? null;
    if (order === 'cost') return row.cost?.spentUsd ?? null;
    return row.movedAt ? Date.parse(row.movedAt) : null;
  };

  return [...items].sort((a, b) => {
    const [x, y] = [key(a), key(b)];
    if (x === null || y === null) return x === y ? a.index - b.index : x === null ? 1 : -1;
    return (desc ? y - x : x - y) || a.index - b.index;
  });
}

/** The area's drafts counted at each level, lowest first, or none where it holds none. */
function draftsOf(area: ReadinessArea): ReadinessRowDraft[] | undefined {
  const counts = new Map<number, number>();
  for (const c of area.capabilities) if (c.draft) counts.set(c.level, (counts.get(c.level) ?? 0) + 1);

  return counts.size === 0 ? undefined : [...counts].map(([level, count]) => ({ level, count })).sort((a, b) => a.level - b.level);
}

/** One area of the chart as a row of the list, the way the server makes one. */
function rowOf(area: ReadinessArea, project: ReadinessProject, now: number): ReadinessAreaRow {
  const above = project.areas.find((a) => a.id === area.parentId);
  const goal = area.goal ?? undefined;
  const move = MOVES[area.name];
  const waits = goal && area.capabilities.some((c) => c.waitsOnPerson && goal.gap.some((g) => g.capabilityId === c.id));
  const why = waits ? 'A question, a hold or a flag on its work waits for somebody.' : goal?.pastDate ? 'Its goal\u2019s day has passed.' : null;
  const start = project.startedByAgents?.find((s) => s.areaId === area.id);

  return {
    kind: 'area',
    id: area.id,
    projectKey: project.key,
    parentId: area.parentId,
    name: area.name,
    path: above ? [above.name] : [],
    heading: area.level === null,
    level: area.level ?? undefined,
    levelName: area.levelName ?? undefined,
    stageName: area.stageName ?? undefined,
    goal: goal && { level: goal.level, levelName: goal.levelName, by: goal.by, met: goal.met, pastDate: goal.pastDate },
    climb: area.climb ?? undefined,
    shaping: area.shaping ?? undefined,
    waitsOn: why === null ? undefined : { who: 'person', why },
    startedByAgent: start && { pitchId: start.pitchId, title: start.title, key: start.key, call: start.call, at: start.at },
    numbers: [],
    movedAt: move === undefined ? undefined : new Date(now - move.daysAgo * DAY).toISOString(),
    drafts: draftsOf(area),
  };
}

/** The chart's read: the sample project's areas as they stand, against `asked`, or the last seven days. */
function readinessOf(state: DemoState, ids: number[], asked: string | null): ReadinessRead {
  const { project } = state;
  const now = state.now.getTime();
  /* Nothing stores a visit here, so a bare read is always a first one. */
  const since = asked === null ? now - 7 * DAY : Date.parse(asked);

  let capId = 1;

  const areas: ReadinessArea[] = AREAS.map((seed): ReadinessArea => {
    const capabilities: ReadinessCapability[] = (seed.caps ?? []).map((c): ReadinessCapability => {
      const held = c.state === 'holds';
      const at = new Date(now - (c.stoppedDaysAgo ?? 3) * DAY).toISOString();
      return {
        id: capId++,
        shortName: c.name,
        name: c.name,
        statement: `${c.name}.`,
        howToTell: 'The check passes against the trunk.',
        level: c.level,
        state: c.state,
        stage: held ? 'delivered' : (c.stage ?? 'not_started'),
        waitsOnPerson: c.waits ?? false,
        newestVerdict:
          c.state === 'not_checked'
            ? null
            : {
                id: capId,
                capabilityId: capId - 1,
                verdict: c.state === 'holds' ? 'holds' : c.state,
                lookedAt: at,
                sha: '3f2a91c',
                author: 'cron',
                at,
              },
        stoppedHoldingAt: c.stoppedDaysAgo === undefined ? null : at,
        ambitionKey: c.epic === undefined ? null : 'CAFE-1',
        ambitionTitle: c.epic === undefined ? null : 'Coffee at every seat',
        servedBy: c.epic === undefined ? [] : [{ key: c.epic[0], title: c.epic[1] }],
        draft: c.draft ?? false,
      };
    });

    const base = {
      id: idOf(seed.name),
      projectId: project.id,
      parentId: seed.under === null ? null : idOf(seed.under),
      name: seed.name,
      summary: seed.summary,
      // The demo's visitor cannot write one, so no area carries a note.
      note: null,
      noteBy: null,
      noteAt: null,
      noteStale: false,
      shaping: seed.asked
        ? { state: 'waiting' as const, place: 1, issueKey: null, askedBy: 'maya', askedAt: new Date(now - DAY / 24).toISOString() }
        : null,
    };

    if (seed.caps === null) {
      return { ...base, level: null, levelName: null, levelStage: null, stageName: null, stops: null, capabilities, levelThen: null, movedAt: null, goal: null };
    }

    /* The level is the one below the lowest capability that does not hold, or the highest written where all do. */
    const failing = capabilities.filter((c) => c.state !== 'holds').map((c) => c.level);
    const written = capabilities.map((c) => c.level);
    const level = failing.length > 0 ? Math.min(...failing) - 1 : written.length > 0 ? Math.max(...written) : 0;
    const stopsAt = failing.length > 0 ? Math.min(...failing) : null;
    const move = MOVES[seed.name];
    const movedAt = move !== undefined && now - move.daysAgo * DAY > since ? now - move.daysAgo * DAY : null;

    return {
      ...base,
      level,
      levelName: LEVELS[level].name,
      levelStage: LEVELS[level].stage,
      stageName: LEVELS[level].stage,
      stops:
        stopsAt === null
          ? null
          : {
              level: stopsAt,
              levelName: LEVELS[stopsAt].name,
              blockers: capabilities.flatMap((c) =>
                c.state !== 'holds' && c.level <= stopsAt
                  ? [{ capabilityId: c.id, shortName: c.shortName, state: c.state, draft: c.draft }]
                  : [],
              ),
            },
      capabilities,
      levelThen: movedAt === null ? level : move.from,
      movedAt: movedAt === null ? null : new Date(movedAt).toISOString(),
      goal: seed.goal === undefined ? null : goalOf(seed.goal, level, capabilities, now),
    };
  });

  const read: ReadinessRead = {
    readAt: state.now.toISOString(),
    since: new Date(since).toISOString(),
    basis: asked === null ? 'week' : 'given',
    levels: LEVELS,
    stages: STAGES,
    projects:
      ids.length === 0 || ids.includes(project.id)
        ? [
            {
              id: project.id,
              key: project.key,
              name: project.name,
              areas,
              ladder: null,
              shaping: { dailyLimit: 5, filedInDay: 0, waiting: AREAS.filter((a) => a.asked).length, nextMayFileAt: null },
            },
          ]
        : [],
  };
  return read;
}
