import { describe, expect, it } from 'vitest';
import { hasOlder, mergeEvents, olderCursor, refreshEvents } from './eventPages';
import type { IssueEvent } from '../types';

const event = (over: Partial<IssueEvent> = {}): IssueEvent => ({
  id: 1,
  actor: 'Nathan',
  kind: 'status_changed',
  payload: null,
  at: '2026-09-28T00:00:00Z',
  ...over,
});

describe('mergeEvents', () => {
  it('drops a duplicate id rather than drawing it twice', () => {
    const shown = [event({ id: 2, at: '2026-09-28T00:02:00Z' })];
    const page = [event({ id: 2, at: '2026-09-28T00:02:00Z' }), event({ id: 1, at: '2026-09-28T00:01:00Z' })];
    expect(mergeEvents(shown, page).map((e) => e.id)).toEqual([2, 1]);
  });

  it('orders newest at first by at, ties broken by id descending', () => {
    const merged = mergeEvents(
      [],
      [
        event({ id: 1, at: '2026-09-28T00:01:00Z' }),
        event({ id: 3, at: '2026-09-28T00:02:00Z' }),
        event({ id: 2, at: '2026-09-28T00:02:00Z' }),
      ],
    );
    expect(merged.map((e) => e.id)).toEqual([3, 2, 1]);
  });

  it('orders by at even where ids run the other way', () => {
    const merged = mergeEvents(
      [],
      [event({ id: 5, at: '2026-09-28T00:01:00Z' }), event({ id: 1, at: '2026-09-28T00:02:00Z' })],
    );
    expect(merged.map((e) => e.id)).toEqual([1, 5]);
  });
});

describe('hasOlder', () => {
  it('is true for a full page', () => {
    expect(hasOlder([event({ id: 1 }), event({ id: 2 })], 2)).toBe(true);
  });

  it('is false for a page shorter than the limit - the last one', () => {
    expect(hasOlder([event({ id: 1 })], 2)).toBe(false);
  });

  it('is false for an empty page', () => {
    expect(hasOlder([], 100)).toBe(false);
  });
});

describe('refreshEvents', () => {
  it('merges where shown is empty', () => {
    const page = [event({ id: 1 })];
    expect(refreshEvents([], page, 100)).toEqual(mergeEvents([], page));
  });

  it('merges where the newest page shares an id with what is shown', () => {
    const shown = [event({ id: 2, at: '2026-09-28T00:02:00Z' }), event({ id: 1, at: '2026-09-28T00:01:00Z' })];
    const page = [event({ id: 3, at: '2026-09-28T00:03:00Z' }), event({ id: 2, at: '2026-09-28T00:02:00Z' })];
    expect(refreshEvents(shown, page, 2).map((e) => e.id)).toEqual([3, 2, 1]);
  });

  it('replaces with the page alone where a full page opened a gap behind it', () => {
    const shown = [event({ id: 2, at: '2026-09-28T00:02:00Z' }), event({ id: 1, at: '2026-09-28T00:01:00Z' })];
    const page = [event({ id: 5, at: '2026-09-28T00:05:00Z' }), event({ id: 4, at: '2026-09-28T00:04:00Z' })];
    expect(refreshEvents(shown, page, 2).map((e) => e.id)).toEqual([5, 4]);
  });

  it('merges a short page that shares no id, since a short page cannot have a gap behind it', () => {
    const shown = [event({ id: 2, at: '2026-09-28T00:02:00Z' }), event({ id: 1, at: '2026-09-28T00:01:00Z' })];
    const page = [event({ id: 5, at: '2026-09-28T00:05:00Z' })];
    expect(refreshEvents(shown, page, 2).map((e) => e.id)).toEqual([5, 2, 1]);
  });
});

describe('olderCursor', () => {
  it('is the id of the last, oldest shown event', () => {
    expect(olderCursor([event({ id: 3 }), event({ id: 2 }), event({ id: 1 })])).toBe(1);
  });

  it('is null off an empty list', () => {
    expect(olderCursor([])).toBeNull();
  });
});
