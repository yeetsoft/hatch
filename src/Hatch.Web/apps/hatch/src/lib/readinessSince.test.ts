import { describe, expect, it } from 'vitest';
import { holdFirstRead } from './ambitionVisit';
import { leadLine } from './readiness';
import { movedCounts, movedPart, movementLabel, movementOf, noteByline, sinceDay, sinceFor, sinceHead, sinceInAddress, sincePressLabel, withoutSince } from './readinessSince';
import type { ReadinessArea } from '../types';

const NOW = new Date('2026-12-18T12:00:00Z');
const SINCE = '2026-12-07T12:00:00Z';

const area = (level: number | null, levelThen: number | null = level, movedAt: string | null = null): ReadinessArea => ({
  id: 1,
  projectId: 1,
  parentId: null,
  name: 'Alerts',
  summary: null,
  level,
  levelName: null,
  levelStage: null,
  stops: null,
  capabilities: [],
  levelThen,
  movedAt,
  note: null,
  noteBy: null,
  noteAt: null,
  noteStale: false,
});

const rose = area(5, 4, '2026-12-11T09:00:00Z');
const fell = area(6, 7, '2026-12-12T09:00:00Z');
const still = area(3);
const heading = area(null);

describe('sinceFor', () => {
  it('sends no since for the last visit before a read is held, and the held one after', () => {
    expect(sinceFor({ kind: 'visit' }, null, NOW, 0)).toBeUndefined();

    const held = holdFirstRead(null, { since: SINCE, basis: 'visit' });
    expect(sinceFor({ kind: 'visit' }, held, NOW, 0)).toBe(SINCE);
    expect(sinceFor({ kind: 'visit' }, holdFirstRead(held, { since: NOW.toISOString(), basis: 'given' }), NOW, 0)).toBe(SINCE);
  });

  it('counts days back from now, whatever is held', () => {
    const held = holdFirstRead(null, { since: SINCE, basis: 'visit' });

    expect(sinceFor({ kind: 'days', days: 7 }, held, NOW, 0)).toBe('2026-12-11T12:00:00.000Z');
    expect(sinceFor({ kind: 'days', days: 30 }, held, NOW, 0)).toBe('2026-11-18T12:00:00.000Z');
  });

  it("reads a chosen day from the reader's midnight", () => {
    expect(sinceFor({ kind: 'date', day: '2026-12-07' }, null, NOW, 0)).toBe('2026-12-07T00:00:00.000Z');
    expect(sinceFor({ kind: 'date', day: '2026-12-07' }, null, NOW, -300)).toBe('2026-12-07T05:00:00.000Z');
  });

  it("sends an instant a link gave as the person wrote it", () => {
    const held = holdFirstRead(null, { since: '2026-12-01T00:00:00Z', basis: 'visit' });

    expect(sinceFor({ kind: 'instant', at: SINCE }, held, NOW, 0)).toBe(SINCE);
    expect(sinceFor({ kind: 'instant', at: '2026-12-07T12:00:00+01:00' }, null, NOW, 0)).toBe('2026-12-07T12:00:00+01:00');
  });
});

describe('sinceInAddress', () => {
  const read = (search: string) => sinceInAddress(new URLSearchParams(search));

  it('reads an instant with a Z', () => {
    expect(read(`since=${encodeURIComponent(SINCE)}`)).toEqual({ kind: 'instant', at: SINCE });
    expect(read('since=2026-12-07T12:00Z')).toEqual({ kind: 'instant', at: '2026-12-07T12:00Z' });
    expect(read('since=2026-12-07T12:00:00.250Z')).toEqual({ kind: 'instant', at: '2026-12-07T12:00:00.250Z' });
  });

  it('reads an instant with an offset, where the plus is written %2B', () => {
    expect(read('since=2026-12-07T12:00:00%2B01:00')).toEqual({ kind: 'instant', at: '2026-12-07T12:00:00+01:00' });
    expect(read('since=2026-12-07T12:00:00-05:00')).toEqual({ kind: 'instant', at: '2026-12-07T12:00:00-05:00' });
  });

  it('ignores an offset whose plus was read as a space', () => {
    expect(read('since=2026-12-07T12:00:00+01:00')).toBeNull();
  });

  it('ignores a bare date, and a time with no zone', () => {
    expect(read('since=2026-12-07')).toBeNull();
    expect(read('since=2026-12-07T12:00:00')).toBeNull();
  });

  it('ignores a value that is not an instant, an empty one and none', () => {
    expect(read('since=')).toBeNull();
    expect(read('since=nonsense')).toBeNull();
    expect(read('since=2026-13-45T25:61:00Z')).toBeNull();
    expect(read('scope=HA')).toBeNull();
    expect(read('')).toBeNull();
  });

  it('reads the instant beside a scope', () => {
    expect(read(`scope=HA&since=${SINCE}`)).toEqual({ kind: 'instant', at: SINCE });
  });
});

describe('withoutSince', () => {
  it('takes since out and keeps the rest, leaving its input alone', () => {
    const params = new URLSearchParams(`scope=HA,AER&since=${SINCE}`);
    const next = withoutSince(params);

    expect(next.has('since')).toBe(false);
    expect(next.get('scope')).toBe('HA,AER');
    expect(params.get('since')).toBe(SINCE);
  });
});

describe('sinceHead', () => {
  it("names the day on the reader's clock, with the year where it is another", () => {
    expect(sinceHead(SINCE, NOW, 0)).toBe('Since 7 Dec');
    expect(sinceHead('2026-12-07T23:00:00Z', NOW, 120)).toBe('Since 8 Dec');
    expect(sinceHead('2025-12-07T12:00:00Z', NOW, 0)).toBe('Since 7 Dec 2025');
  });
});

describe('sinceDay', () => {
  it("is the day the head says, in the reader's offset", () => {
    expect(sinceDay(SINCE, NOW, 0)).toBe('7 Dec');
    expect(sinceDay('2026-12-07T23:00:00Z', NOW, 120)).toBe('8 Dec');
    expect(sinceHead(SINCE, NOW, 0)).toBe(`Since ${sinceDay(SINCE, NOW, 0)}`);
  });
});

describe('sincePressLabel', () => {
  it('reads the visit label with no choice made, and the head label otherwise', () => {
    expect(sincePressLabel({ kind: 'visit' }, 'Since 7 Dec')).toBe('Since you last looked');
    expect(sincePressLabel({ kind: 'days', days: 7 }, 'Since 7 Dec')).toBe('Since 7 Dec');
  });
});

describe('movementOf', () => {
  it('says which way an area went, from what and when', () => {
    expect(movementOf(rose, NOW, 0)).toEqual({ direction: 'up', from: 4, day: '11 Dec' });
    expect(movementOf(fell, NOW, 0)).toEqual({ direction: 'down', from: 7, day: '12 Dec' });
  });

  it('is nothing for a still area, a heading, or a level missing either side', () => {
    expect(movementOf(still, NOW, 0)).toBeNull();
    expect(movementOf(heading, NOW, 0)).toBeNull();
    expect(movementOf(area(5, null, SINCE), NOW, 0)).toBeNull();
    expect(movementOf(area(5, 4, null), NOW, 0)).toBeNull();
  });

  it('is named for a screen reader in words', () => {
    expect(movementLabel(movementOf(rose, NOW, 0)!)).toBe('rose from 4 on 11 Dec');
    expect(movementLabel(movementOf(fell, NOW, 0)!)).toBe('fell from 7 on 12 Dec');
  });
});

describe('movedPart', () => {
  const words = (areas: ReadinessArea[]) => movedPart(areas, SINCE, NOW, 0)?.map((p) => p.text).join('') ?? null;

  it('counts both ways', () => {
    expect(movedCounts([rose, rose, fell, still, heading])).toEqual({ up: 2, down: 1 });
    expect(words([rose, rose, fell, still])).toBe('2 moved up and 1 fell since 7 Dec');
  });

  it('leaves out a count of nothing, and the whole where both count nothing', () => {
    expect(words([rose, still])).toBe('1 moved up since 7 Dec');
    expect(words([fell, still])).toBe('1 fell since 7 Dec');
    expect(words([still, heading])).toBeNull();
  });

  it('stands in the lead line before the time the page was read', () => {
    expect(leadLine([rose, fell], '2026-12-18T10:42:00Z', NOW, 0, SINCE)).toBe(
      '2 areas on the 1 to 9 TRL scale · median TRL 5.5 · 1 moved up and 1 fell since 7 Dec · read today at 10:42',
    );
  });
});

describe('noteByline', () => {
  const noted = { note: 'Invite-only for now.', noteBy: 'ada', noteAt: '2026-12-13T09:00:00Z' };

  it('signs a note with its writer and the day, year left off in this one', () => {
    expect(noteByline(noted, NOW, 0)).toBe('ada, 13 Dec:');
  });

  it('adds the year where the note is from another', () => {
    expect(noteByline({ ...noted, noteAt: '2025-12-13T09:00:00Z' }, NOW, 0)).toBe('ada, 13 Dec 2025:');
  });

  it('reads the day on the reader\'s own clock', () => {
    expect(noteByline({ ...noted, noteAt: '2026-12-13T23:30:00Z' }, NOW, 120)).toBe('ada, 14 Dec:');
  });

  it('is null where there is no note to sign', () => {
    expect(noteByline({ note: null, noteBy: null, noteAt: null }, NOW, 0)).toBeNull();
    expect(noteByline({ ...noted, noteBy: null }, NOW, 0)).toBeNull();
  });
});
