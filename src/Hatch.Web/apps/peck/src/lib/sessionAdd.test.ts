import { describe, expect, it } from 'vitest';
import { addOf, blankAdd, hoursOf, momentAtOrAfter, openingDay, typeEnd, typeHours, type AddTyped } from './sessionAdd';

const typed = (over: Partial<AddTyped> = {}): AddTyped => ({ ...blankAdd('2026-11-05'), ...over });

describe('hoursOf', () => {
  it('reads a decimal with a point or a comma', () => {
    expect(hoursOf('1.5')).toBe(1.5);
    expect(hoursOf('1,5')).toBe(1.5);
    expect(hoursOf('.5')).toBe(0.5);
    expect(hoursOf(' 2 ')).toBe(2);
  });

  it('reads nothing as nothing', () => {
    for (const bad of ['', 'abc', '0', '0.0', '-1', '1.5h', '25', '1.2.3']) expect(hoursOf(bad)).toBeNull();
  });
});

describe('addOf', () => {
  it('knows nothing of a blank form, and cannot be sent', () => {
    const view = addOf(blankAdd('2026-11-05'));

    expect(view).toMatchObject({ startAt: null, endAt: null, end: '', hours: '', sendable: false });
  });

  it('works the hours out from a typed end, exact, to two places', () => {
    const view = addOf(typed({ start: '09:00', end: '10:20' }));

    expect(view.hours).toBe('1.33');
    expect(view.sendable).toBe(true);
    expect(view.endAt?.getTime()).toBe((view.startAt as Date).getTime() + 80 * 60_000);
  });

  it('works the end out from typed hours', () => {
    const view = addOf(typeHours(typed({ start: '09:00' }), '1.5'));

    expect(view.end).toBe('10:30');
    expect(view.hours).toBe('1.5');
    expect(view.sendable).toBe(true);
  });

  it('lets whichever was typed last win', () => {
    const first = typeHours(typed({ start: '09:00' }), '1.5');
    const second = typeEnd(first, '12:00');

    expect(addOf(second)).toMatchObject({ end: '12:00', hours: '3.00' });
    expect(addOf(typeHours(second, '2'))).toMatchObject({ end: '11:00', hours: '2' });
  });

  it('moves the end with the start while the hours were typed, and the hours while the end was', () => {
    expect(addOf({ ...typeHours(typed({ start: '09:00' }), '2'), start: '10:00' }).end).toBe('12:00');
    expect(addOf({ ...typeEnd(typed({ start: '09:00' }), '11:00'), start: '10:00' }).hours).toBe('1.00');
  });

  it('reads an end that is not after the start as the next day, so a session may run past midnight', () => {
    const view = addOf(typed({ start: '22:00', end: '01:30' }));

    expect(view.hours).toBe('3.50');
    expect(view.sendable).toBe(true);
    expect((view.endAt as Date).getDate()).toBe(6);
  });

  it('reads an end equal to the start as a full day', () => {
    expect(addOf(typed({ start: '09:00', end: '09:00' })).hours).toBe('24.00');
  });

  it('runs hours past midnight too, and shows the clock time of the end', () => {
    const view = addOf(typeHours(typed({ start: '23:00' }), '2'));

    expect(view.end).toBe('01:00');
    expect((view.endAt as Date).getDate()).toBe(6);
  });

  it('rounds the end of odd hours to the minute', () => {
    expect(addOf(typeHours(typed({ start: '09:00' }), '0.33')).end).toBe('09:20');
  });

  it('cannot be sent without a start, or without an end, or with hours that are not hours', () => {
    expect(addOf(typed({ end: '10:00' })).sendable).toBe(false);
    expect(addOf(typed({ start: '09:00' })).sendable).toBe(false);
    expect(addOf(typeHours(typed({ start: '09:00' }), 'lots')).sendable).toBe(false);
    expect(addOf(typeHours(typed({ start: '09:00' }), '0')).sendable).toBe(false);
  });

  it('cannot be sent for a day that is none', () => {
    expect(addOf(typed({ day: '', start: '09:00', end: '10:00' })).sendable).toBe(false);
  });
});

describe('momentAtOrAfter', () => {
  const start = new Date(2026, 10, 5, 22, 0);

  it('is the start\'s own day where the time is not behind it, else the next', () => {
    expect(momentAtOrAfter(start, '23:15')?.getDate()).toBe(5);
    expect(momentAtOrAfter(start, '22:00')?.getTime()).toBe(start.getTime());
    expect(momentAtOrAfter(start, '00:30')?.getDate()).toBe(6);
  });

  it('is null for what is no time', () => {
    expect(momentAtOrAfter(start, '')).toBeNull();
    expect(momentAtOrAfter(start, '25:00')).toBeNull();
    expect(momentAtOrAfter(start, '9:00')).toBeNull();
  });
});

describe('openingDay', () => {
  it('is the day asked for where it is a real day not after today', () => {
    expect(openingDay('2026-11-05', '2026-12-14')).toBe('2026-11-05');
    expect(openingDay('2026-12-14', '2026-12-14')).toBe('2026-12-14');
  });

  it('is today for none, a day ahead, or what is no day', () => {
    for (const asked of [null, '', '2026-12-15', '2026-02-30', '2026-13-01', 'yesterday', '2026-1-5']) expect(openingDay(asked, '2026-12-14')).toBe('2026-12-14');
  });
});
