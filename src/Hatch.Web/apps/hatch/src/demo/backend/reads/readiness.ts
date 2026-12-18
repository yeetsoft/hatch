/* The readiness read: where each area of the sample project stands on the
   Technology Readiness Level scale. The areas are written here, as the sample
   writes its issues, and each one's level and what stops the next is worked out
   from its capabilities the way the server works them out: a level is the highest
   one with everything at or below it holding. The scale's words are the
   server's, carried across unchanged. */

import type {
  ReadinessArea,
  ReadinessCapability,
  ReadinessLevel,
  ReadinessRead,
  ReadinessStage,
  ReadinessVerdict,
} from '../../../types';
import { numbersOf } from '../filters';
import { get, json, type Route } from '../router';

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
}

interface AreaSeed {
  name: string;
  summary: string | null;
  /** The name of the area above, or null at the top. */
  under: string | null;
  /** Null for a heading: an area with areas under it and nothing of its own. */
  caps: Seed[] | null;
}

const hold = (name: string, level: number): Seed => ({ name, level, state: 'holds' });

/** The areas in the order a person gave them: each top-level area, then the ones under it. */
const AREAS: AreaSeed[] = [
  {
    name: 'Ordering',
    summary: 'A drink ordered from the table',
    under: null,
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
    ],
  },
  {
    name: 'Barista screen',
    summary: 'Every placed order, in the order it came',
    under: 'Ordering',
    caps: [hold('A placed order appears at once', 4), hold('An order is marked made', 5), hold('The screen runs unattended all day', 7)],
  },
  {
    name: 'Menus',
    summary: 'What is on offer this season',
    under: null,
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

/** The sample's one project. A read narrowed to a project that is not it has no areas to show. */
export const routes: Route[] = [
  get('/api/readiness', ({ state, query }) => {
    const { project } = state;
    const ids = numbersOf(query, 'projectId');
    const now = state.now.getTime();

    const areaIds = new Map<string, number>(AREAS.map((a, i) => [a.name, i + 1]));
    const idOf = (name: string): number => {
      const id = areaIds.get(name);
      if (id === undefined) throw new Error(`The sample has no area named ${name}.`);
      return id;
    };
    let capId = 1;

    const areas: ReadinessArea[] = AREAS.map((seed): ReadinessArea => {
      const capabilities: ReadinessCapability[] = (seed.caps ?? []).map((c): ReadinessCapability => {
        const held = c.state === 'holds';
        const at = new Date(now - (c.stoppedDaysAgo ?? 3) * DAY).toISOString();
        return {
          id: capId++,
          shortName: c.name,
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
        };
      });

      const base = {
        id: idOf(seed.name),
        projectId: project.id,
        parentId: seed.under === null ? null : idOf(seed.under),
        name: seed.name,
        summary: seed.summary,
      };

      if (seed.caps === null) {
        return { ...base, level: null, levelName: null, levelStage: null, stops: null, capabilities };
      }

      /* The level is the one below the lowest capability that does not hold, or the highest written where all do. */
      const failing = capabilities.filter((c) => c.state !== 'holds').map((c) => c.level);
      const written = capabilities.map((c) => c.level);
      const level = failing.length > 0 ? Math.min(...failing) - 1 : written.length > 0 ? Math.max(...written) : 0;
      const stopsAt = failing.length > 0 ? Math.min(...failing) : null;

      return {
        ...base,
        level,
        levelName: LEVELS[level].name,
        levelStage: LEVELS[level].stage,
        stops:
          stopsAt === null
            ? null
            : {
                level: stopsAt,
                levelName: LEVELS[stopsAt].name,
                blockers: capabilities.flatMap((c) =>
                  c.state !== 'holds' && c.level <= stopsAt
                    ? [{ capabilityId: c.id, shortName: c.shortName, state: c.state }]
                    : [],
                ),
              },
        capabilities,
      };
    });

    const read: ReadinessRead = {
      readAt: state.now.toISOString(),
      levels: LEVELS,
      stages: STAGES,
      projects: ids.length === 0 || ids.includes(project.id) ? [{ id: project.id, key: project.key, name: project.name, areas }] : [],
    };
    return json(read);
  }),
];
