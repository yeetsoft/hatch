import { describe, expect, it } from 'vitest';
import { begin, cut, elapsed, endAt, MIN_SECONDS } from './stretch';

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
