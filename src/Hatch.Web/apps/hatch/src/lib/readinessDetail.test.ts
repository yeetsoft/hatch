import { describe, expect, it } from 'vitest';
import { areaEventWords, areaInAddress, byLevelDescending, missingAbove, paceInAddress, reveal, toggle, verdictWords, withoutPace } from './readinessDetail';
import type { CapabilityVerdict, ProjectEvent, ReadinessArea, ReadinessCapability, ReadinessLevel } from '../types';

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

const area = (capabilities: ReadinessCapability[] = []): ReadinessArea => ({
  id: 1,
  projectId: 1,
  parentId: null,
  name: 'Alerts',
  summary: null,
  level: 5,
  levelName: null,
  levelStage: null,
  stops: null,
  capabilities,
  levelThen: null,
  movedAt: null,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
});

const levels: ReadinessLevel[] = Array.from({ length: 10 }, (_, level) => ({
  level,
  name: `Level ${level}`,
  stage: '',
  meaning: '',
  proof: '',
}));

describe('byLevelDescending', () => {
  it('groups by level, highest first, naming each from the scale', () => {
    const a = area([cap({ id: 1, level: 3 }), cap({ id: 2, level: 6 }), cap({ id: 3, level: 6 })]);
    expect(byLevelDescending(a, levels)).toEqual([
      { level: 6, name: 'Level 6', caps: [a.capabilities[1], a.capabilities[2]] },
      { level: 3, name: 'Level 3', caps: [a.capabilities[0]] },
    ]);
  });

  it('leaves out a level with no capability', () => {
    expect(byLevelDescending(area([cap({ level: 4 })]), levels)).toHaveLength(1);
  });
});

describe('missingAbove', () => {
  it('names one missing level', () => {
    expect(missingAbove(area([cap({ level: 8 })]))).toBe(
      'Nothing is written at 9. A goal above 8 needs a capability there first.',
    );
  });

  it('names two missing levels joined by "or"', () => {
    expect(missingAbove(area([cap({ level: 7 })]))).toBe(
      'Nothing is written at 8 or 9. A goal above 7 needs a capability there first.',
    );
  });

  it('names three or more with commas before the last "or"', () => {
    expect(missingAbove(area([cap({ level: 6 })]))).toBe(
      'Nothing is written at 7, 8 or 9. A goal above 6 needs a capability there first.',
    );
  });

  it('is null at level 9', () => {
    expect(missingAbove(area([cap({ level: 9 })]))).toBeNull();
  });

  it('is null with no capability', () => {
    expect(missingAbove(area([]))).toBeNull();
  });
});

describe('verdictWords', () => {
  const now = new Date('2026-12-18T12:00:00Z');
  const verdict = (over: Partial<CapabilityVerdict> = {}): CapabilityVerdict => ({
    id: 1,
    capabilityId: 1,
    verdict: 'holds',
    lookedAt: '2026-12-18T10:00:00Z',
    sha: '3f2a91cdef',
    author: 'maya',
    at: '2026-12-18T10:00:00Z',
    ...over,
  });

  it('says not checked yet with no verdict', () => {
    expect(verdictWords(null, now)).toBe('Not checked yet');
  });

  it('says the word, the author, today and the sha\'s first seven characters', () => {
    expect(verdictWords(verdict(), now)).toBe('Holds, maya, today, 3f2a91c');
  });

  it('says does not hold and could not be told for the other two words', () => {
    expect(verdictWords(verdict({ verdict: 'does_not_hold' }), now)).toContain('Does not hold,');
    expect(verdictWords(verdict({ verdict: 'cannot_tell' }), now)).toContain('Could not be told,');
  });

  it('names the day for a verdict on an earlier day', () => {
    expect(verdictWords(verdict({ at: '2026-12-12T10:00:00Z' }), now)).toBe('Holds, maya, 12 Dec, 3f2a91c');
  });

  it("names the reader's day, never today, where an offset is given", () => {
    expect(verdictWords(verdict(), now, 0)).toBe('Holds, maya, 18 Dec, 3f2a91c');
    expect(verdictWords(verdict({ at: '2026-12-18T23:00:00Z' }), now, 120)).toBe('Holds, maya, 19 Dec, 3f2a91c');
    expect(verdictWords(null, now, 0)).toBe('Not checked yet');
  });
});

describe('areaEventWords', () => {
  const capsById = new Map<number, ReadinessCapability>([[1, cap({ id: 1, shortName: 'Rate limits' })]]);
  const event = (over: Partial<ProjectEvent> = {}): ProjectEvent => ({
    id: 1,
    projectId: 1,
    areaId: 1,
    capabilityId: null,
    actor: 'maya',
    kind: 'area_added',
    payload: null,
    at: '2026-12-18T10:00:00Z',
    ...over,
  });

  it('says which way a level went, from what to what, and on which day', () => {
    const changed = (from: number | null, to: number) =>
      areaEventWords(
        event({ kind: 'level_changed', payload: { from, to, cause: 'verdict' }, at: '2026-12-11T10:00:00Z' }),
        capsById,
        0,
        new Date('2026-12-18T12:00:00Z'),
      );

    expect(changed(4, 5)).toBe('Level rose from 4 to 5 · 11 Dec');
    expect(changed(7, 6)).toBe('Level fell from 7 to 6 · 11 Dec');
    expect(changed(null, 0)).toBe('Level started at 0 · 11 Dec');
  });

  it("names a level change's day on the reader's clock", () => {
    const e = event({ kind: 'level_changed', payload: { from: 4, to: 5 }, at: '2026-12-11T23:00:00Z' });

    expect(areaEventWords(e, capsById, 120, new Date('2026-12-18T12:00:00Z'))).toBe('Level rose from 4 to 5 · 12 Dec');
  });

  it('says who asked for the next levels', () => {
    expect(areaEventWords(event({ kind: 'shaping_asked', actor: 'ada' }), capsById)).toBe('Next levels asked for by ada.');
  });

  it('names the ticket the next levels were filed as', () => {
    expect(areaEventWords(event({ kind: 'shaping_filed', payload: { issueKey: 'AER-41' } }), capsById)).toBe('Next levels filed as AER-41.');
    expect(areaEventWords(event({ kind: 'shaping_filed', payload: {} }), capsById)).toBe('Next levels filed.');
  });

  it('says why an ask for next levels went away', () => {
    expect(areaEventWords(event({ kind: 'shaping_withdrawn', payload: { why: 'person' } }), capsById)).toBe('Ask for next levels withdrawn.');
    expect(areaEventWords(event({ kind: 'shaping_withdrawn', payload: { why: 'nothing_left' } }), capsById)).toBe(
      'Ask for next levels dropped: nothing is left above its level.',
    );
  });

  it('says an area was added', () => {
    expect(areaEventWords(event({ kind: 'area_added' }), capsById)).toBe('Added.');
    expect(areaEventWords(event({ kind: 'area_added', payload: { pitchId: 12 } }), capsById)).toBe('Added from pitch 12.');
  });

  it('names what an area was renamed to', () => {
    const e = event({ kind: 'area_renamed', payload: { from: { name: 'Old', summary: null }, to: { name: 'New', summary: null } } });
    expect(areaEventWords(e, capsById)).toBe('Renamed to "New".');
  });

  it('says its summary changed when the name did not', () => {
    const e = event({ kind: 'area_renamed', payload: { from: { name: 'Same', summary: 'a' }, to: { name: 'Same', summary: 'b' } } });
    expect(areaEventWords(e, capsById)).toBe('Its summary changed.');
  });

  it('says where an area moved to', () => {
    const toTop = event({ kind: 'area_moved', payload: { from: { parentId: 2 }, to: { parentId: null } } });
    expect(areaEventWords(toTop, capsById)).toBe('Moved to the top level.');
    const underAnother = event({ kind: 'area_moved', payload: { from: { parentId: null }, to: { parentId: 2 } } });
    expect(areaEventWords(underAnother, capsById)).toBe('Moved under another area.');
  });

  it('says an area was removed', () => {
    expect(areaEventWords(event({ kind: 'area_removed' }), capsById)).toBe('Removed.');
  });

  it('says who set a note and what it said, and who cleared it', () => {
    const set = event({ kind: 'note_set', actor: 'ada', payload: { id: 1, from: null, to: 'Invite-only for now' } });
    expect(areaEventWords(set, capsById)).toBe('Note set by ada: "Invite-only for now".');
    expect(areaEventWords(event({ kind: 'note_set', actor: 'ada', payload: {} }), capsById)).toBe('Note set by ada.');
    const cleared = event({ kind: 'note_cleared', actor: 'grace', payload: { id: 1, from: 'x', to: null } });
    expect(areaEventWords(cleared, capsById)).toBe('Note cleared by grace.');
  });

  it('names the capability a capability event is about, from the read, or falls back where it is gone', () => {
    const added = event({ kind: 'capability_added', capabilityId: 1 });
    expect(areaEventWords(added, capsById)).toBe('Rate limits added.');
    const removed = event({ kind: 'capability_removed', capabilityId: 99 });
    expect(areaEventWords(removed, capsById)).toBe('A capability removed.');
  });

  it('says a capability judgement by its word', () => {
    expect(areaEventWords(event({ kind: 'capability_judged', capabilityId: 1, payload: { verdict: 'holds' } }), capsById)).toBe('Rate limits now holds.');
    expect(areaEventWords(event({ kind: 'capability_judged', capabilityId: 1, payload: { verdict: 'does_not_hold' } }), capsById)).toBe('Rate limits does not hold.');
    expect(areaEventWords(event({ kind: 'capability_judged', capabilityId: 1, payload: { verdict: 'cannot_tell' } }), capsById)).toBe('Rate limits could not be told.');
  });

  it('says a placement', () => {
    const placed = event({ kind: 'capability_placed', capabilityId: 1, payload: { from: { areaId: null }, to: { areaId: 1, level: 5 } } });
    expect(areaEventWords(placed, capsById)).toBe('Rate limits placed here at level 5.');
    const takenOut = event({ kind: 'capability_placed', capabilityId: 1, payload: { from: { areaId: 1 }, to: { areaId: null } } });
    expect(areaEventWords(takenOut, capsById)).toBe('Rate limits taken out of this area.');
  });

  it('says a goal set with its day, with the year', () => {
    const set = event({ kind: 'goal_set', payload: { from: null, to: { level: 7, by: '2027-06-30' } } });
    expect(areaEventWords(set, capsById)).toBe('Goal set to TRL 7 by 30 Jun 2027.');
    expect(areaEventWords(event({ kind: 'goal_set', payload: { from: null, to: { level: 7, by: null } } }), capsById)).toBe('Goal set to TRL 7.');
  });

  it('says a goal changed by level, or by day where the level stood', () => {
    const level = event({ kind: 'goal_set', payload: { from: { level: 6, by: null }, to: { level: 7, by: null } } });
    expect(areaEventWords(level, capsById)).toBe('Goal changed from TRL 6 to TRL 7.');
    const day = event({ kind: 'goal_set', payload: { from: { level: 7, by: null }, to: { level: 7, by: '2027-03-31' } } });
    expect(areaEventWords(day, capsById)).toBe('Goal TRL 7 moved to 31 Mar 2027.');
  });

  it("says which key set a goal, and on whose allowance", () => {
    const set = event({ kind: 'goal_set', actor: 'ci', payload: { from: null, to: { level: 3, by: null }, onAllowanceOf: 'Sam' } });
    expect(areaEventWords(set, capsById)).toBe("Goal set to TRL 3. By ci, on Sam's allowance.");
  });

  it('says a goal cleared, with the level it was', () => {
    expect(areaEventWords(event({ kind: 'goal_cleared', payload: { from: { level: 7, by: null }, to: null } }), capsById)).toBe('Goal TRL 7 cleared.');
  });

  it('says a climb started, with the level it climbs to', () => {
    const started = event({ kind: 'climb_started', payload: { climbId: 'c1', goal: 6, raisedBy: 'maya' } });
    expect(areaEventWords(started, capsById)).toBe('Climb started to TRL 6.');
    expect(areaEventWords(event({ kind: 'climb_started', payload: {} }), capsById)).toBe('Climb started.');
  });

  it('says a level filed, with the issue it became, or that one was where the payload is bare', () => {
    expect(areaEventWords(event({ kind: 'level_filed', payload: { level: 3, issueKey: 'AER-9' } }), capsById)).toBe('TRL 3 filed as AER-9.');
    expect(areaEventWords(event({ kind: 'level_filed', payload: {} }), capsById)).toBe('A level was filed.');
  });

  it('says why a climb waits, in the sentence the board wrote', () => {
    const reason = 'Level 3 needs shaping first: write a capability there.';
    const waiting = event({ kind: 'climb_waiting', payload: { climbId: 'c1', level: 3, why: 'shaping', reason } });
    expect(areaEventWords(waiting, capsById)).toBe(`Climb waiting. ${reason}`);
    expect(areaEventWords(event({ kind: 'climb_waiting', payload: {} }), capsById)).toBe('Climb waiting.');
  });

  it('says why a climb ended', () => {
    const ended = (why: string) => areaEventWords(event({ kind: 'climb_ended', payload: { climbId: 'c1', why } }), capsById);
    expect(ended('lowered')).toBe('Climb ended: the goal was lowered.');
    expect(ended('cleared')).toBe('Climb ended: the goal was cleared.');
    expect(ended('met')).toBe('Climb ended: the goal was met.');
    expect(ended('no_ladder')).toBe('Climb ended: the project has no ladder now.');
    expect(ended('heading')).toBe('Climb ended: the area is a heading now.');
    expect(ended('nothing_left')).toBe('Climb ended: no level up to the goal files anything more.');
    expect(ended('restarted')).toBe('Climb ended: the goal was sent again.');
    expect(areaEventWords(event({ kind: 'climb_ended', payload: {} }), capsById)).toBe('Climb ended.');
  });

  it('says a goal put on the board, with the ambition it became', () => {
    const payload = { id: 4, ambition: 'AER-160', carried: [1, 2], staying: [3] };
    expect(areaEventWords(event({ kind: 'goal_slotted', payload }), capsById)).toBe('Goal put on the board as AER-160.');
  });

  it('prints an unknown kind as its own name', () => {
    expect(areaEventWords(event({ kind: 'something_new' }), capsById)).toBe('something_new');
  });
});

describe('toggle', () => {
  it('opens a closed area and closes an open one', () => {
    expect([...toggle(new Set(), 1)]).toEqual([1]);
    expect([...toggle(new Set([1]), 1)]).toEqual([]);
  });

  it('may hold several open at once', () => {
    expect([...toggle(new Set([1]), 2)].sort()).toEqual([1, 2]);
  });
});

describe('reveal', () => {
  it('opens the area and asks to scroll the capability into view', () => {
    expect(reveal(new Set(), 1, 5)).toEqual({ open: new Set([1]), scrollTo: 5 });
  });

  it('keeps what was already open', () => {
    expect(reveal(new Set([2]), 1, 5).open).toEqual(new Set([2, 1]));
  });
});

describe('areaInAddress', () => {
  const read = (search: string) => areaInAddress(new URLSearchParams(search));

  it('reads the area the address names', () => {
    expect(read('area=7')).toBe(7);
  });

  it('refuses anything but a positive whole number', () => {
    for (const search of ['', 'area=', 'area=abc', 'area=0', 'area=-1', 'area=1.5']) expect(read(search)).toBeUndefined();
  });
});

describe('paceInAddress', () => {
  const read = (search: string) => paceInAddress(new URLSearchParams(search));

  it('reads the project the address names, and nothing where it names none', () => {
    expect(read('pace=AER')).toBe('AER');
    expect(read('pace=')).toBeUndefined();
    expect(read('scope=AER')).toBeUndefined();
  });

  it('is taken out of the address alone', () => {
    expect(withoutPace(new URLSearchParams('scope=AER&pace=AER')).toString()).toBe('scope=AER');
  });
});

describe('an area\'s history for a project with a ladder', () => {
  const event = (kind: string, payload: ProjectEvent['payload']): ProjectEvent => ({
    id: 1,
    projectId: 1,
    areaId: 1,
    capabilityId: null,
    actor: 'maya',
    kind,
    payload,
    at: '2026-12-18T10:00:00Z',
  });
  const words = (e: ProjectEvent) => areaEventWords(e, new Map(), 0, new Date('2026-12-18T12:00:00Z'), 'Level');

  it('says Level in each goal line', () => {
    expect(words(event('goal_set', { from: { level: 5, by: null }, to: { level: 7, by: null } }))).toBe('Goal changed from Level 5 to Level 7.');
    expect(words(event('goal_set', { to: { level: 7, by: null } }))).toBe('Goal set to Level 7.');
    expect(words(event('goal_set', { from: { level: 7, by: null }, to: { level: 7, by: '2027-01-15' } }))).toBe('Goal Level 7 moved to 15 Jan 2027.');
    expect(words(event('goal_cleared', { from: { level: 7 } }))).toBe('Goal Level 7 cleared.');
    expect(words(event('climb_started', { goal: 7 }))).toBe('Climb started to Level 7.');
    expect(words(event('level_filed', { level: 3, issueKey: 'AER-9' }))).toBe('Level 3 filed as AER-9.');
  });
});
