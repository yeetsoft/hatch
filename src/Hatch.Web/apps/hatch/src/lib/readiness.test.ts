import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import {
  areasOf,
  bandCounts,
  countsOf,
  dotLabel,
  dotsByLevel,
  goalDay,
  stageOfArea,
  counted,
  inScope,
  leadLine,
  leadParts,
  levelCounts,
  lookOf,
  medianOf,
  medianWords,
  readWords,
} from './readiness';
import type { ReadinessArea, ReadinessCapability, ReadinessProject } from '../types';

const cap = (over: Partial<ReadinessCapability> = {}): ReadinessCapability => ({
  id: 1,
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

const STAGE_OF = (level: number | null) =>
  level === null ? null : level <= 3 ? 'Concept' : level <= 5 ? 'Prototype' : level === 6 ? 'Beta' : 'Live';

const area = (level: number | null, over: Partial<ReadinessArea> = {}): ReadinessArea => ({
  id: 1,
  projectId: 1,
  parentId: null,
  name: 'An area',
  summary: null,
  level,
  levelName: level === null ? null : 'A level',
  levelStage: STAGE_OF(level),
  stops: null,
  capabilities: [],
  levelThen: null,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
  ...over,
});

describe('lookOf', () => {
  it('draws a holding capability as delivered, whatever else is true of it', () => {
    expect(lookOf(cap({ state: 'holds', stoppedHoldingAt: '2026-12-12T00:00:00Z', waitsOnPerson: true, stage: 'building' }))).toBe(
      'delivered',
    );
  });

  it('draws one that held and no longer does as stopped, ahead of waiting and in flight', () => {
    expect(
      lookOf(cap({ state: 'does_not_hold', stoppedHoldingAt: '2026-12-12T00:00:00Z', waitsOnPerson: true, stage: 'building' })),
    ).toBe('stopped');
  });

  it('draws one that waits on a person as waiting, ahead of in flight', () => {
    expect(lookOf(cap({ state: 'does_not_hold', waitsOnPerson: true, stage: 'building' }))).toBe('waiting');
  });

  it.each(['planned', 'building', 'in_review'])('draws a capability whose work is %s as in flight', (stage) => {
    expect(lookOf(cap({ stage }))).toBe('in-progress');
  });

  it('draws the rest as not started, a judged "does not hold" that never held among them', () => {
    expect(lookOf(cap())).toBe('not-started');
    expect(lookOf(cap({ state: 'does_not_hold' }))).toBe('not-started');
    expect(lookOf(cap({ state: 'cannot_tell', stage: 'not_started' }))).toBe('not-started');
  });
});

describe('countsOf', () => {
  it('counts an area\'s capabilities by their look and leaves out a look with none', () => {
    const counts = countsOf(
      area(4, {
        capabilities: [cap({ state: 'holds' }), cap({ state: 'holds' }), cap({ stage: 'building' }), cap()],
      }),
    );
    expect(counts).toEqual({ delivered: 2, 'in-progress': 1, 'not-started': 1 });
  });
});

describe('counted', () => {
  it('takes an area at level 0 and never a heading', () => {
    expect(counted([area(0), area(null), area(5)])).toHaveLength(2);
  });
});

describe('medianOf', () => {
  it('is the middle level of an odd count, in any order', () => {
    expect(medianOf([9, 1, 5].map((l) => area(l)))).toBe(5);
  });

  it('is the .5 between the middle two of an even count', () => {
    expect(medianOf([4, 5, 6, 7].map((l) => area(l)))).toBe(5.5);
    expect(medianOf([4, 6].map((l) => area(l)))).toBe(5);
  });

  it('leaves a heading out, and keeps level 0', () => {
    expect(medianOf([area(null), area(0), area(2), area(4)])).toBe(2);
  });

  it('is null with nothing counted', () => {
    expect(medianOf([area(null)])).toBeNull();
    expect(medianOf([])).toBeNull();
  });

  it('is said as a whole number, or with one decimal for a .5', () => {
    expect(medianWords(5)).toBe('5');
    expect(medianWords(5.5)).toBe('5.5');
  });
});

describe('bandCounts and levelCounts', () => {
  const areas = [area(0), area(2), area(3), area(5), area(6), area(8), area(null)];

  it('counts each stage by the stage the area says, with level 0 in Concept and a heading nowhere', () => {
    expect(bandCounts(areas)).toEqual({ concept: 3, prototype: 1, beta: 1, live: 1 });
  });

  it('counts each level 0 to 9', () => {
    expect(levelCounts(areas)).toEqual([1, 0, 1, 1, 0, 1, 1, 0, 1, 0]);
  });
});

describe('the lead line', () => {
  const now = new Date('2026-12-18T11:30:00Z');
  const read = '2026-12-18T10:42:00Z';
  const eleven = [1, 2, 2, 3, 4, 4, 5, 5, 6, 6, 7].map((l) => area(l));

  it('reads as the design writes it', () => {
    expect(leadLine([...eleven, area(null)], read, now, 0)).toBe(
      '11 areas on the 1 to 9 TRL scale · median TRL 4 · read today at 10:42',
    );
  });

  it('says one area in the singular', () => {
    expect(leadLine([area(5)], read, now, 0)).toBe('1 area on the 1 to 9 TRL scale · median TRL 5 · read today at 10:42');
  });

  it('shows one decimal for a median between two levels', () => {
    expect(leadLine([area(4), area(5)], read, now, 0)).toContain('median TRL 4.5');
  });

  it('counts every set goal after the median, and those past their date in their own part', () => {
    const goal = { level: 7, levelName: 'x', by: '2027-06-30', met: false, pastDate: false, nothingWritten: false, gap: [] };
    const areas = [
      area(5, { goal }),
      area(6, { goal: { ...goal, pastDate: true } }),
      area(7, { goal: { ...goal, met: true } }),
      area(4),
    ];

    expect(leadLine(areas, read, now, 0)).toBe(
      '4 areas on the 1 to 9 TRL scale · median TRL 5.5 · 3 goals, 1 past its date · read today at 10:42',
    );
    expect(leadParts(areas, read, now, 0)[2]).toEqual([
      { text: '3 goals', strong: true },
      { text: ', ' },
      { text: '1 past its date', warn: true },
    ]);
  });

  it('says one goal in the singular and leaves out a past part of none', () => {
    const goal = { level: 7, levelName: 'x', by: null, met: false, pastDate: false, nothingWritten: false, gap: [] };

    expect(leadLine([area(5, { goal })], read, now, 0)).toBe('1 area on the 1 to 9 TRL scale · median TRL 5 · 1 goal · read today at 10:42');
  });

  it('leaves out a part that would count nothing', () => {
    expect(leadLine([area(null)], read, now, 0)).toBe('read today at 10:42');
  });

  it('names the day, never today, on paper', () => {
    expect(readWords(read, now, 0)).toBe('read today at 10:42');
    expect(readWords(read, now, 0, true)).toBe('read 18 Dec at 10:42');
    expect(leadLine([area(5)], read, now, 0, undefined, true)).toBe(
      '1 area on the 1 to 9 TRL scale · median TRL 5 · read 18 Dec at 10:42',
    );
    expect(leadLine([area(5)], read, now, 0, undefined, false)).toContain('read today at 10:42');
  });

  it('reads the time on the reader\'s clock, and names the day when it is not today', () => {
    expect(readWords(read, now, 60)).toBe('read today at 11:42');
    expect(readWords('2026-12-12T10:42:00Z', now, 0)).toBe('read 12 Dec at 10:42');
  });
});

describe('inScope', () => {
  const projects: ReadinessProject[] = [
    { id: 1, key: 'AA', name: 'Alpha', areas: [area(1)] },
    { id: 2, key: 'BB', name: 'Beta', areas: [area(2), area(3)] },
  ];

  it('keeps every project with no ids, and only those named otherwise', () => {
    expect(inScope(projects, [])).toHaveLength(2);
    expect(inScope(projects, [2]).map((p) => p.key)).toEqual(['BB']);
    expect(areasOf(inScope(projects, [2]))).toHaveLength(2);
  });
});

describe('dotLabel', () => {
  it('names the capability, its look and the epics behind it', () => {
    expect(
      dotLabel(cap({ shortName: 'Rate limits per partner', stage: 'building', servedBy: [{ key: 'AER-152', title: 'Sandbox' }, { key: 'AER-9', title: 'Keys' }] })),
    ).toBe('Rate limits per partner, In flight, AER-152, AER-9');
  });

  it('names no epic where none serves it', () => {
    expect(dotLabel(cap({ shortName: 'Sign-in', state: 'holds' }))).toBe('Sign-in, Holds');
  });
});

describe('dotsByLevel', () => {
  it('groups capabilities by level, lowest first, keeping the read\'s order within one', () => {
    const groups = dotsByLevel(area(5, { capabilities: [cap({ id: 1, level: 6 }), cap({ id: 2, level: 3 }), cap({ id: 3, level: 6 })] }));
    expect(groups.map((g) => [g.level, g.caps.map((c) => c.id)])).toEqual([
      [3, [2]],
      [6, [1, 3]],
    ]);
  });
});

describe('stageOfArea', () => {
  it('reads the stage the area says, Concept at level 0, and none for a heading', () => {
    expect(stageOfArea(area(0))?.id).toBe('concept');
    expect(stageOfArea(area(6))?.id).toBe('beta');
    expect(stageOfArea(area(null))).toBeNull();
  });
});


// The words the chat message says too: ReadinessMessageTests reads the same file.
describe('the words shared with the chat message', () => {
interface WordsCase {
    name: string;
    since?: string;
    areas: ReadinessArea[];
    lead: string[];
    sentences: Record<string, string | null>;
    goalDays: Record<string, string>;
    stateWords: Record<string, string | null>;
    gapSentences: Record<string, string>;
    nothingWritten: Record<string, string>;
    moved: string[];
  }
  
  const words = JSON.parse(readFileSync(new URL('./readinessWords.fixture.json', import.meta.url), 'utf8')) as {
    now: string;
    offsetMinutes: number;
    since: string;
    cases: WordsCase[];
  };

  for (const c of words.cases) {
    describe(c.name, () => {
      it('says the lead line', () => {
        const parts = leadParts(c.areas, words.now, new Date(words.now), words.offsetMinutes, c.since ?? words.since).slice(0, -1);

        expect(parts.map((part) => part.map((p) => p.text).join(''))).toEqual(c.lead);
      });

      it('says each goal day', () => {
        const days = Object.fromEntries(c.areas.filter((a) => a.goal?.by).map((a) => [a.id, goalDay(a.goal!.by!)]));

        expect(days).toEqual(c.goalDays);
      });
    });
  }
});

describe('the lead line for a project with a ladder', () => {
  const now = new Date('2026-12-18T11:30:00Z');
  const read = '2026-12-18T10:42:00Z';

  it('says Level where it says TRL, and drops TRL from the scale', () => {
    expect(leadLine([area(5)], read, now, 0, undefined, false, 'Level')).toBe(
      '1 area on the 1 to 9 scale · median Level 5 · read today at 10:42',
    );
  });

  it('keeps the house words with no label given', () => {
    expect(leadLine([area(5)], read, now, 0)).toContain('on the 1 to 9 TRL scale · median TRL 5');
  });
});
