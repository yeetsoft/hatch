import { describe, expect, it } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import { toLocalInput } from './clockTime';
import { changeOf, editOf, refusalField, UNTOUCHED } from './sessionEdit';

const at = (hours: number, minutes = 0, seconds = 0) => new Date(2026, 11, 5, hours, minutes, seconds).getTime();
const NOW = at(15);
const local = (moment: number) => toLocalInput(new Date(moment));

const ended = (extra: Partial<TimeSession> = {}): TimeSession => ({
  id: 'ws-1',
  startedAt: at(9, 14, 37),
  endedAt: at(11, 52, 4),
  purpose: null,
  notes: [],
  tickets: [], lines: [],
  seconds: 9447,
  hours: 2.5,
  focus: null,
  ...extra,
});
const running = (extra: Partial<TimeSession> = {}): TimeSession => ({ ...ended(), endedAt: null, seconds: null, hours: null, ...extra });

describe('editOf', () => {
  it('holds what the session holds for a box not typed in, and sees no change', () => {
    const edit = editOf(ended({ purpose: 'Planning' }), UNTOUCHED, NOW);

    expect(edit).toMatchObject({ start: local(at(9, 14)), end: local(at(11, 52)), purpose: 'Planning', changed: false, sendable: true });
  });

  it('holds what was typed, and sees the change', () => {
    const edit = editOf(ended(), { start: local(at(8, 30)), end: null, purpose: null }, NOW);

    expect(edit).toMatchObject({ start: local(at(8, 30)), startChanged: true, endChanged: false, purposeChanged: false, changed: true });
  });

  it('sees no change in a box typed back to the session\'s own minute', () => {
    const edit = editOf(ended(), { start: local(at(9, 14)), end: local(at(11, 52)), purpose: '' }, NOW);

    expect(edit.changed).toBe(false);
  });

  it('works out the length of the span as typed, in seconds', () => {
    expect(editOf(ended(), { start: local(at(8, 0)), end: local(at(10, 0)), purpose: null }, NOW).span).toBe(2 * 3600);
  });

  it('uses the session\'s own seconds for a box not changed', () => {
    expect(editOf(ended(), UNTOUCHED, NOW).span).toBe(9447);
    expect(editOf(ended(), { start: null, end: local(at(12, 0)), purpose: null }, NOW).span).toBe(at(12, 0) / 1000 - at(9, 14, 37) / 1000);
  });

  it.each([
    ['an end before the start', { start: null, end: local(at(9, 0)), purpose: null }],
    ['a start after the end', { start: local(at(12, 0)), end: null, purpose: null }],
    ['an end at the start', { start: local(at(10, 0)), end: local(at(10, 0)), purpose: null }],
    ['an end that was emptied', { start: null, end: '', purpose: null }],
    ['a start that was emptied', { start: '', end: null, purpose: null }],
  ])('has no span for %s', (_, typed) => {
    expect(editOf(ended(), typed, NOW).span).toBeNull();
  });

  it('is not sendable where a changed time box was emptied', () => {
    expect(editOf(ended(), { start: '', end: null, purpose: null }, NOW).sendable).toBe(false);
    expect(editOf(ended(), { start: null, end: '', purpose: null }, NOW).sendable).toBe(false);
    expect(editOf(ended(), { start: null, end: null, purpose: '' }, NOW).sendable).toBe(true);
  });

  it('runs a running session\'s span to now', () => {
    expect(editOf(running(), UNTOUCHED, NOW).span).toBe((NOW - at(9, 14, 37)) / 1000);
    expect(editOf(running(), { start: local(at(14, 0)), end: null, purpose: null }, NOW).span).toBe(3600);
  });

  it('never sees the end of a running session as changed', () => {
    const edit = editOf(running(), { start: null, end: local(at(12, 0)), purpose: null }, NOW);

    expect(edit.endChanged).toBe(false);
    expect(edit.changed).toBe(false);
  });

  it('sees a purpose cleared on a session that had one', () => {
    expect(editOf(ended({ purpose: 'Planning' }), { start: null, end: null, purpose: '' }, NOW)).toMatchObject({ purposeChanged: true, purpose: '' });
  });
});

describe('changeOf', () => {
  it('is empty where nothing changed', () => {
    expect(changeOf(editOf(ended(), UNTOUCHED, NOW))).toEqual({});
  });

  it('sends only what changed, the times as ISO moments', () => {
    const change = changeOf(editOf(ended(), { start: local(at(8, 30)), end: null, purpose: 'Planning' }, NOW));

    expect(change).toEqual({ startedAt: new Date(at(8, 30)).toISOString(), purpose: 'Planning' });
  });

  it('sends an empty purpose, which clears it', () => {
    expect(changeOf(editOf(ended({ purpose: 'Planning' }), { start: null, end: null, purpose: '' }, NOW))).toEqual({ purpose: '' });
  });

  it('sends the end of an ended session', () => {
    expect(changeOf(editOf(ended(), { start: null, end: local(at(12, 30)), purpose: null }, NOW))).toEqual({ endedAt: new Date(at(12, 30)).toISOString() });
  });
});

describe('refusalField', () => {
  const typed = { start: local(at(8, 0)), end: local(at(12, 30)), purpose: 'x' };

  it('is the end if the end changed, else the start, else the purpose', () => {
    expect(refusalField(editOf(ended(), typed, NOW))).toBe('end');
    expect(refusalField(editOf(ended(), { ...typed, end: null }, NOW))).toBe('start');
    expect(refusalField(editOf(ended(), { ...typed, end: null, start: null }, NOW))).toBe('purpose');
  });

  it('is the start for a running session whose end box was typed in', () => {
    expect(refusalField(editOf(running(), { start: local(at(8, 0)), end: local(at(12, 0)), purpose: null }, NOW))).toBe('start');
  });
});
