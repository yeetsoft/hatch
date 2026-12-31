import { describe, expect, it } from 'vitest';
import {
  blockedReasons,
  humanWorkTitle,
  isBlockedHumanWork,
  isReadyHumanWork,
  readyReason,
  type HumanWorkSubject,
} from './humanWorkState';
import type { HumanWorkState, Parked } from '../types';

const state = (over: Partial<HumanWorkState> = {}): HumanWorkState => ({
  ready: false,
  startsAt: null,
  waitsOn: [],
  waitsOnFrom: null,
  waitsOnBeyondScope: false,
  ...over,
});

const parked = (pause: Parked['pause'], from: string | null = null): Parked => ({
  pause,
  from,
  since: '2027-01-01T00:00:00Z',
  by: null,
});

const card = (over: Partial<HumanWorkState> = {}, rest: Partial<HumanWorkSubject> = {}): HumanWorkSubject => ({
  humanWorkState: state(over),
  ...rest,
});

const texts = (subject: HumanWorkSubject) => blockedReasons(subject).map((reason) => reason.text);

describe('ready and blocked', () => {
  it('reads ready work as ready, with no reason against it', () => {
    const ready = card({ ready: true });
    expect(isReadyHumanWork(ready)).toBe(true);
    expect(isBlockedHumanWork(ready)).toBe(false);
    expect(blockedReasons(ready)).toEqual([]);
  });

  it('reads work with a state that is not ready as blocked', () => {
    const blocked = card({ waitsOn: ['AER-2'] });
    expect(isBlockedHumanWork(blocked)).toBe(true);
    expect(isReadyHumanWork(blocked)).toBe(false);
  });

  it.each([null, undefined])('reads a %s state as neither, even on a parked card', (humanWorkState) => {
    const other: HumanWorkSubject = { humanWorkState, parked: parked('own') };
    expect(isReadyHumanWork(other)).toBe(false);
    expect(isBlockedHumanWork(other)).toBe(false);
    expect(blockedReasons(other)).toEqual([]);
    expect(readyReason({ humanWorkState, dependsOnKeys: [] })).toBeNull();
  });
});

describe('blockedReasons', () => {
  it.each([
    [parked('own'), 'Paused: a person set this aside.', null],
    [parked('ancestor', 'AER-4'), 'Paused: AER-4 above this is paused.', 'AER-4'],
    [parked('ancestor'), 'Paused: a ticket above this is paused.', null],
    [parked('project'), 'Paused: its project is paused.', null],
  ])('says a pause: %o', (pause, text, from) => {
    expect(blockedReasons(card({}, { parked: pause }))).toEqual([{ kind: 'paused', text, from }]);
  });

  it('says a start date as the day that was typed', () => {
    expect(blockedReasons(card({ startsAt: '2027-01-15' }))).toEqual([
      { kind: 'starts', text: 'Starts on 15 Jan 2027.', from: null },
    ]);
  });

  it('says a start with a time as the day it falls on for the reader', () => {
    const local = new Date(2027, 0, 15, 17, 0).toISOString();
    expect(texts(card({ startsAt: local }))).toEqual(['Starts on 15 Jan 2027.']);
  });

  it('counts its own open tickets', () => {
    expect(blockedReasons(card({ waitsOn: ['AER-2', 'AER-3'] }))).toEqual([
      { kind: 'waits', text: 'Waits on 2 tickets that are not done.', from: null },
    ]);
    expect(texts(card({ waitsOn: ['AER-2'] }))).toEqual(['Waits on 1 ticket that is not done.']);
  });

  it('names the ancestor whose tickets they are', () => {
    expect(blockedReasons(card({ waitsOn: ['AER-2'], waitsOnFrom: 'AER-4' }))).toEqual([
      { kind: 'waits', text: 'AER-4 above this waits on 1 ticket that is not done.', from: 'AER-4' },
    ]);
  });

  it('says an ancestor the reader may not see is above', () => {
    const hidden = card({ waitsOn: ['AER-2'] }, { fromBeyondScope: ['humanWorkWaitsOn'] });
    expect(blockedReasons(hidden)).toEqual([
      { kind: 'waits', text: 'A ticket above this waits on 1 ticket that is not done.', from: null },
    ]);
  });

  it('says only the outside-scope sentence where no blocker is visible', () => {
    const beyond = card({ waitsOnBeyondScope: true }, { fromBeyondScope: ['humanWorkWaitsOn'] });
    expect(blockedReasons(beyond)).toEqual([
      { kind: 'beyond', text: 'Waits on an issue in a project outside your scope', from: null },
    ]);
  });

  it('says the outside-scope sentence after the visible blockers', () => {
    expect(texts(card({ waitsOn: ['AER-2'], waitsOnBeyondScope: true }))).toEqual([
      'Waits on 1 ticket that is not done.',
      'Waits on an issue in a project outside your scope',
    ]);
  });

  it('says every reason in order: the pause, the date, then the tickets', () => {
    const all = card({ startsAt: '2027-01-15', waitsOn: ['AER-2'] }, { parked: parked('own') });
    expect(blockedReasons(all).map((reason) => reason.kind)).toEqual(['paused', 'starts', 'waits']);
  });
});

describe('readyReason', () => {
  const ready = state({ ready: true });

  it.each([
    [['AER-1', 'AER-2', 'AER-3'], 'All 3 tickets it waits on are done.'],
    [['AER-1'], 'The ticket it waits on is done.'],
    [[], 'It waits on no other ticket.'],
  ])('counts %o', (dependsOnKeys, sentence) => {
    expect(readyReason({ humanWorkState: ready, dependsOnKeys })).toBe(sentence);
  });

  it('says nothing for blocked work', () => {
    expect(readyReason({ humanWorkState: state({ waitsOn: ['AER-2'] }), dependsOnKeys: ['AER-2'] })).toBeNull();
  });
});

describe('humanWorkTitle', () => {
  const title = (over: Partial<HumanWorkState> = {}, rest: Partial<Parameters<typeof humanWorkTitle>[0]> = {}) =>
    humanWorkTitle({ humanWork: 'human', humanWorkFrom: null, humanWorkState: state(over), ...rest });
  const blocked = (clauses: string) => `Human work, blocked - ${clauses}. No runner picks it up.`;

  it('says ready work is a person\'s to do now', () => {
    expect(title({ ready: true })).toBe('Human work, ready - a person does this one now, and no runner picks it up');
    expect(title({ ready: true }, { humanWorkFrom: 'AER-4' })).toBe(
      'Human work, ready - a person does this one now, and no runner picks it up, inherited from AER-4',
    );
  });

  it('ends a blocked title on the ancestor the value is inherited from', () => {
    expect(title({ waitsOn: ['AER-2'] }, { humanWorkFrom: 'AER-4' })).toBe(
      'Human work, blocked - waits on AER-2. No runner picks it up, inherited from AER-4',
    );
  });

  it.each([
    [parked('own'), 'paused'],
    [parked('project'), 'its project is paused'],
    [parked('ancestor', 'AER-4'), 'AER-4 above this is paused'],
    [parked('ancestor'), 'a ticket above this is paused'],
  ])('names a pause: %o', (pause, clause) => {
    expect(title({}, { parked: pause })).toBe(blocked(clause));
  });

  it('names a start date', () => {
    expect(title({ startsAt: '2027-01-15' })).toBe(blocked('starts on 15 Jan 2027'));
  });

  it.each([
    [['AER-12'], 'waits on AER-12'],
    [['AER-12', 'AER-14'], 'waits on AER-12 and AER-14'],
    [['AER-6', 'AER-9', 'AER-42'], 'waits on AER-6, AER-9 and AER-42'],
  ])('names the tickets waited on: %o', (waitsOn, clause) => {
    expect(title({ waitsOn })).toBe(blocked(clause));
  });

  it('names the ancestor whose tickets they are', () => {
    expect(title({ waitsOn: ['AER-2'], waitsOnFrom: 'AER-4' })).toBe(blocked('waits on AER-2 through AER-4 above this'));
  });

  it('names no ancestor the reader may not see', () => {
    expect(title({ waitsOn: ['AER-2'] })).toBe(blocked('waits on AER-2'));
  });

  it('says a wait outside the reader\'s scope without a key', () => {
    expect(title({ waitsOnBeyondScope: true })).toBe(blocked('waits on an issue in a project outside your scope'));
  });

  it('says every reason in order', () => {
    const all = { startsAt: '2027-01-15', waitsOn: ['AER-2'], waitsOnBeyondScope: true };
    expect(title(all, { parked: parked('own') })).toBe(
      blocked('paused; starts on 15 Jan 2027; waits on AER-2; waits on an issue in a project outside your scope'),
    );
  });

  it('still reads as a sentence where no reason reaches the reader', () => {
    expect(title()).toBe('Human work, blocked. No runner picks it up.');
  });

  it.each([null, undefined])('says neither ready nor blocked for a %s state', (humanWorkState) => {
    expect(humanWorkTitle({ humanWork: 'human', humanWorkFrom: 'AER-4', humanWorkState })).toBe(
      'Human work - a person does this one, and no runner picks it up, inherited from AER-4',
    );
  });
});
