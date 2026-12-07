import { describe, expect, it } from 'vitest';
import { asks, begin, counted, cut, elapsed, endAt, lastActiveFor, LONG_SECONDS, MIN_SECONDS, type Owed } from './stretch';

const AT = Date.UTC(2026, 11, 5, 9, 14);
const clock = { at: AT };
const after = (seconds: number) => AT + seconds * 1000;
const stretch = () => begin('AAA', 'AAA-1', AT);

describe('begin', () => {
  it('opens with nothing banked unless told', () => {
    expect(stretch()).toEqual({ list: 'AAA', todo: 'AAA-1', startedAt: AT, banked: 0 });
    expect(begin('AAA', 'AAA-1', AT, 42).banked).toBe(42);
  });
});

describe('elapsed', () => {
  it('counts whole seconds, rounded down', () => {
    expect(elapsed(stretch(), AT + 9999)).toBe(9);
    expect(elapsed(stretch(), AT + 10_000)).toBe(10);
  });

  it('never goes below nothing', () => {
    expect(elapsed(stretch(), AT - 5000)).toBe(0);
  });

  it('keeps counting after a long gap, as when a phone slept', () => {
    clock.at = AT + 3 * 60 * 60 * 1000 + 1500;
    expect(elapsed(stretch(), clock.at)).toBe(3 * 60 * 60 + 1);
  });
});

describe('endAt', () => {
  const now = after(60);

  it('is now where nothing else is named', () => {
    expect(endAt({ now }, stretch())).toBe(now);
  });

  it('is the close time of a todo closed elsewhere', () => {
    expect(endAt({ closedAt: new Date(after(30)).toISOString(), now }, stretch())).toBe(after(30));
  });

  it('is never later than now', () => {
    expect(endAt({ closedAt: new Date(after(600)).toISOString(), now }, stretch())).toBe(now);
  });

  it('is never earlier than the start', () => {
    expect(endAt({ closedAt: new Date(after(-600)).toISOString(), now }, stretch())).toBe(AT);
  });

  it('reads a close time that does not parse as none', () => {
    expect(endAt({ closedAt: 'not a time', now }, stretch())).toBe(now);
    expect(endAt({ closedAt: null, now }, stretch())).toBe(now);
  });

  it('is a now that is itself before the start, which then ran no time', () => {
    expect(elapsed(stretch(), endAt({ now: AT - 1000 }, stretch()))).toBe(0);
  });
});

describe('cut', () => {
  it('drops nine seconds and banks nothing', () => {
    expect(cut(begin('AAA', 'AAA-1', AT, 5), after(9))).toEqual({ change: null, banked: 5 });
  });

  it('keeps exactly ten', () => {
    expect(MIN_SECONDS).toBe(10);
    expect(cut(stretch(), after(10))).toEqual({ change: { startedAt: new Date(AT).toISOString(), ranSeconds: 10 }, banked: 10 });
  });

  it('keeps eleven, and adds it to what was banked', () => {
    expect(cut(begin('AAA', 'AAA-1', AT, 5), after(11))).toEqual({ change: { startedAt: new Date(AT).toISOString(), ranSeconds: 11 }, banked: 16 });
  });

  it('drops a stretch that ends before it began', () => {
    expect(cut(stretch(), after(-30))).toEqual({ change: null, banked: 0 });
  });

  it('counts whole seconds from the start to the end named, not to now', () => {
    expect(cut(stretch(), AT + 12_900).change?.ranSeconds).toBe(12);
  });
});

describe('asks', () => {
  it('does not ask at exactly two hours, and asks the second after', () => {
    expect(LONG_SECONDS).toBe(7200);
    expect(asks(7200)).toBe(false);
    expect(asks(7201)).toBe(true);
  });
});

describe('lastActiveFor', () => {
  it('is the stretch’s own where it has one, clamped to the end', () => {
    expect(lastActiveFor({ ...stretch(), lastActiveAt: AT + 30_000 }, after(60))).toBe(AT + 30_000);
    expect(lastActiveFor({ ...stretch(), lastActiveAt: AT + 90_000 }, after(60))).toBe(after(60));
  });

  it('is the start where the stretch has none', () => {
    expect(lastActiveFor(stretch(), after(60))).toBe(AT);
  });

  it('is never before the start', () => {
    expect(lastActiveFor({ ...stretch(), lastActiveAt: AT - 5000 }, after(60))).toBe(AT);
  });
});

describe('counted', () => {
  const owe = (more: Partial<Owed> = {}): Owed => ({
    id: 'o1',
    list: 'AAA',
    todo: 'AAA-1',
    startedAt: AT,
    endedAt: after(LONG_SECONDS + 500),
    lastActiveAt: after(LONG_SECONDS),
    ranSeconds: LONG_SECONDS + 500,
    ...more,
  });

  it('is everything that ran, for all', () => {
    expect(counted(owe(), { kind: 'all' })).toBe(LONG_SECONDS + 500);
  });

  it('is nothing, for none', () => {
    expect(counted(owe(), { kind: 'none' })).toBe(0);
  });

  it('is the whole seconds up to the time named, for until', () => {
    expect(counted(owe(), { kind: 'until', at: after(90) })).toBe(90);
  });

  it('is nothing at the very start, under MIN_SECONDS', () => {
    expect(counted(owe(), { kind: 'until', at: owe().startedAt })).toBe(0);
    expect(counted(owe(), { kind: 'until', at: after(9) })).toBe(0);
  });

  it('is everything that ran at the very end', () => {
    const row = owe();
    expect(counted(row, { kind: 'until', at: row.endedAt })).toBe(row.ranSeconds);
  });

  it('clamps a time named outside the stretch to its start or its end', () => {
    const row = owe();
    expect(counted(row, { kind: 'until', at: row.startedAt - 60_000 })).toBe(0);
    expect(counted(row, { kind: 'until', at: row.endedAt + 60_000 })).toBe(row.ranSeconds);
  });
});
