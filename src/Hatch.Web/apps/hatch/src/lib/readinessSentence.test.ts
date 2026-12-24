import { describe, expect, it } from 'vitest';
import { readFileSync } from 'node:fs';
import { sentenceOf, sentenceText } from './readinessSentence';
import type { ReadinessArea, ReadinessBlocker, ReadinessCapability } from '../types';

const cap = (id: number, over: Partial<ReadinessCapability> = {}): ReadinessCapability => ({
  id,
  shortName: `Capability ${id}`,
  name: null,
  statement: '',
  howToTell: '',
  level: 6,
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

const blocker = (c: ReadinessCapability): ReadinessBlocker => ({
  capabilityId: c.id,
  shortName: c.shortName,
  state: c.state === 'holds' ? 'not_checked' : c.state,
  draft: c.draft,
});

/** An area at level 5 stopped by `caps`, each at level 6. */
const stoppedBy = (...caps: ReadinessCapability[]): Pick<ReadinessArea, 'level' | 'stops' | 'capabilities' | 'goal'> => ({
  level: 5,
  stops: { level: 6, levelName: 'Shown in a relevant setting', blockers: caps.map(blocker) },
  capabilities: caps,
});

describe('the phrase for each capability that stops a level', () => {
  it('says a capability that stopped holding with the day, in en-GB on UTC', () => {
    const c = cap(1, { state: 'does_not_hold', stoppedHoldingAt: '2026-12-12T23:30:00Z' });
    expect(sentenceText(stoppedBy(c))).toBe('To TRL 6: Capability 1 stopped holding on 12 Dec.');
  });

  it('says one that waits on a person', () => {
    const c = cap(1, { state: 'does_not_hold', waitsOnPerson: true, stage: 'building' });
    expect(sentenceText(stoppedBy(c))).toBe('To TRL 6: Capability 1 waits on a person.');
  });

  it.each([
    ['planned', 'is planned'],
    ['building', 'is being built'],
    ['in_review', 'is in review'],
  ])('says one whose work is %s: %s', (stage, words) => {
    expect(sentenceText(stoppedBy(cap(1, { stage })))).toBe(`To TRL 6: Capability 1 ${words}.`);
  });

  it('says a verdict of cannot tell', () => {
    expect(sentenceText(stoppedBy(cap(1, { state: 'cannot_tell' })))).toBe('To TRL 6: Capability 1 could not be told.');
  });

  it('says a verdict of does not hold', () => {
    expect(sentenceText(stoppedBy(cap(1, { state: 'does_not_hold' })))).toBe('To TRL 6: Capability 1 does not hold yet.');
  });

  it('says one that was never checked', () => {
    expect(sentenceText(stoppedBy(cap(1)))).toBe('To TRL 6: Capability 1 has not been checked.');
  });

  it('says a draft that was never checked is a draft', () => {
    expect(sentenceText(stoppedBy(cap(1, { draft: true })))).toBe('To TRL 6: Capability 1 is a draft.');
  });

  it.each([
    [{ state: 'does_not_hold' as const }, 'does not hold yet'],
    [{ state: 'cannot_tell' as const }, 'could not be told'],
    [{ stage: 'building' }, 'is being built'],
    [{ waitsOnPerson: true }, 'waits on a person'],
  ])('reads a draft with more to say as before: %o', (over, words) => {
    expect(sentenceText(stoppedBy(cap(1, { draft: true, ...over })))).toBe(`To TRL 6: Capability 1 ${words}.`);
  });

  it('puts the stopped-holding phrase ahead of the work being done on it', () => {
    const c = cap(1, { state: 'does_not_hold', stoppedHoldingAt: '2026-12-12T00:00:00Z', stage: 'building' });
    expect(sentenceText(stoppedBy(c))).toContain('stopped holding on 12 Dec');
  });
});

describe('how many are named', () => {
  const building = cap(1, { stage: 'building' });
  const notHolding = cap(2, { state: 'does_not_hold' });
  const unchecked = cap(3);
  const another = cap(4);

  it('names two, in the order of the blockers, joined with a semicolon', () => {
    expect(sentenceText(stoppedBy(building, notHolding))).toBe(
      'To TRL 6: Capability 1 is being built; Capability 2 does not hold yet.',
    );
  });

  it('names the first of three or more and counts the rest', () => {
    expect(sentenceText(stoppedBy(unchecked, building, notHolding))).toBe(
      'To TRL 6: Capability 3 has not been checked, and 2 more.',
    );
    expect(sentenceText(stoppedBy(unchecked, building, notHolding, another))).toContain(', and 3 more.');
  });

  it('draws each capability name apart from the words around it', () => {
    const parts = sentenceOf(stoppedBy(building, notHolding)) ?? [];
    expect(parts.filter((p) => p.name).map((p) => p.text)).toEqual(['Capability 1', 'Capability 2']);
  });
});

describe('a stop after a gap', () => {
  it('names the level it stops at as given, not the level above the area', () => {
    const draft = cap(1, { level: 9 });
    const area = { level: 4, stops: { level: 9, levelName: 'Shown in operation', blockers: [blocker(draft)] }, capabilities: [draft] };
    expect(sentenceText(area)).toBe('To TRL 9: Capability 1 has not been checked.');
  });
});

describe('the sentences where no capability is named', () => {
  it('says nothing is written above the level', () => {
    const area = { level: 7, stops: null, capabilities: [cap(1, { level: 7, state: 'holds' })] };
    expect(sentenceText(area)).toBe('Nothing is written above TRL 7.');
  });

  it('says nothing is written yet on an area with no capability', () => {
    expect(sentenceText({ level: 0, stops: null, capabilities: [] })).toBe('Nothing is written yet.');
  });

  it('says nothing is left to prove at 9', () => {
    const area = { level: 9, stops: null, capabilities: [cap(1, { level: 9, state: 'holds' })] };
    expect(sentenceText(area)).toBe('Nothing is left to prove.');
  });

  it('draws no sentence for a heading', () => {
    expect(sentenceOf({ level: null, stops: null, capabilities: [] })).toBeNull();
  });
});

describe('the sentence where the goal is on the board', () => {
  const goal = (board: { key: string; title: string; stage: string } | null) => ({
    level: 6,
    levelName: 'Shown in a relevant setting',
    by: null,
    met: false,
    pastDate: false,
    nothingWritten: false,
    gap: [],
    board,
  });

  it('ends with the ambition it is on the board as', () => {
    const area = { ...stoppedBy(cap(1)), goal: goal({ key: 'AER-160', title: 'Billing to TRL 6', stage: 'planned' }) };
    expect(sentenceText(area)).toBe('To TRL 6: Capability 1 has not been checked. On the board as AER-160.');
  });

  it('says nothing more where it is not on the board', () => {
    expect(sentenceText({ ...stoppedBy(cap(1)), goal: goal(null) })).toBe('To TRL 6: Capability 1 has not been checked.');
  });
});

// The words the chat message says too: ReadinessMessageTests reads the same file.
describe('the sentences shared with the chat message', () => {
  interface WordsCase {
    name: string;
    areas: ReadinessArea[];
    sentences: Record<string, string | null>;
    stateWords: Record<string, string | null>;
    gapSentences: Record<string, string>;
    nothingWritten: Record<string, string>;
    moved: string[];
  }

  const words = JSON.parse(readFileSync(new URL('./readinessWords.fixture.json', import.meta.url), 'utf8')) as {
    now: string;
    offsetMinutes: number;
    since: string;
    cases: (WordsCase & { since?: string })[];
  };

  for (const c of words.cases) {
    it(`says each area's sentence: ${c.name}`, () => {
      const said = Object.fromEntries(c.areas.map((a) => [a.id, sentenceText(a)]));

      expect(said).toEqual(c.sentences);
    });
  }
});

describe('the sentence for a project with a ladder', () => {
  it('says Level where it says TRL', () => {
    expect(sentenceText(stoppedBy(cap(1, { state: 'cannot_tell' })), 'Level')).toBe('To Level 6: Capability 1 could not be told.');
    expect(sentenceText({ level: 4, stops: null, capabilities: [cap(1, { level: 4 })] }, 'Level')).toBe('Nothing is written above Level 4.');
  });

  it('says TRL with no label', () => {
    expect(sentenceText(stoppedBy(cap(1, { state: 'cannot_tell' })))).toBe('To TRL 6: Capability 1 could not be told.');
  });
});
