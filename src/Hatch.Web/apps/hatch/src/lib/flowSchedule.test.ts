import { describe, expect, it } from 'vitest';
import {
  DEFAULT_FLOW_FIELDS,
  FLOW_EVERY_CHOICES,
  NO_FLOW_SCHEDULE,
  flowChanged,
  flowFieldsFromRow,
  flowLine,
  flowWhen,
  nextFlowLine,
} from './flowSchedule';
import type { ChatFlowScheduleRow } from '../types';

/* Every instant is shown in a zone handed in, so these cases do not depend on the machine's own. */

// 13:00 in Berlin (+1), 07:00 in New York (-5).
const NOW = new Date('2027-01-20T12:00:00Z');

const row = (over: Partial<NonNullable<ChatFlowScheduleRow['schedule']>> | null = {}): ChatFlowScheduleRow => ({
  roomId: 1,
  channelName: 'spotlite-updates',
  workspaceId: 1,
  workspaceName: 'Acme',
  projects: ['SPO'],
  carriesOthers: false,
  schedule:
    over === null
      ? null
      : {
          everyHours: 4,
          startsAt: '09:00',
          timeZone: 'Europe/Berlin',
          setBy: 'Someone',
          setAt: '2027-01-01T00:00:00Z',
          // 17:00 in Berlin, the same day.
          nextPostAt: '2027-01-20T16:00:00Z',
          nextIsDaily: false,
          ...over,
        },
});

describe('the defaults', () => {
  it('start at 4 hours from 09:00', () => {
    expect(DEFAULT_FLOW_FIELDS).toEqual({ everyHours: 4, from: '09:00' });
    expect(FLOW_EVERY_CHOICES).toEqual([1, 2, 3, 4, 6, 8, 12, 24]);
  });

  it('are what a room with no schedule opens on', () => {
    expect(flowFieldsFromRow(row(null), 'Europe/Berlin')).toEqual({ everyHours: 4, from: '09:00' });
    expect(flowFieldsFromRow(null, 'Europe/Berlin')).toEqual({ everyHours: 4, from: '09:00' });
  });
});

describe("a room's flow line", () => {
  it('says no schedule where there is none', () => {
    expect(flowLine(row(null), 'Europe/Berlin', NOW)).toBe(NO_FLOW_SCHEDULE);
    expect(NO_FLOW_SCHEDULE).toBe('No flow report is scheduled.');
  });

  it('words a 4 hour schedule, with today for the next post', () => {
    expect(flowLine(row({ nextPostAt: '2027-01-20T12:00:00Z' }), 'Europe/Berlin', NOW)).toBe(
      "Flow report: every 4 hours from 09:00, with the week's chart at 09:00. Next post 13:00 today.",
    );
  });

  it('reads one hour as every hour', () => {
    expect(flowLine(row({ everyHours: 1 }), 'Europe/Berlin', NOW)).toContain('Flow report: every hour from 09:00,');
  });

  it('reads 24 hours as every 24 hours', () => {
    expect(flowLine(row({ everyHours: 24 }), 'Europe/Berlin', NOW)).toContain('every 24 hours from 09:00');
  });

  it('says tomorrow, and the weekday and date beyond it', () => {
    expect(flowLine(row({ nextPostAt: '2027-01-21T08:00:00Z' }), 'Europe/Berlin', NOW)).toContain(
      'Next post 09:00 tomorrow.',
    );
    expect(flowLine(row({ nextPostAt: '2027-01-29T08:00:00Z' }), 'Europe/Berlin', NOW)).toContain(
      'Next post 09:00 on Friday 29 January.',
    );
  });

  it('adds the year where it is not this one', () => {
    expect(flowWhen(new Date('2028-01-07T08:00:00Z'), 'Europe/Berlin', NOW)).toBe('09:00 on Friday 7 January 2028');
  });

  it('tells today by the reader\'s own calendar, not the server\'s', () => {
    // 23:30 in Berlin the 20th is 22:30Z; in Tokyo it is 07:30 on the 21st.
    const late = new Date('2027-01-20T22:30:00Z');
    expect(flowWhen(late, 'Asia/Tokyo', new Date('2027-01-20T12:00:00Z'))).toBe('07:30 tomorrow');
    expect(flowWhen(late, 'Europe/Berlin', new Date('2027-01-20T12:00:00Z'))).toBe('23:30 today');
  });

  it('says where the schedule was set in another zone, and shows the reader\'s clock', () => {
    const line = flowLine(row({ nextPostAt: '2027-01-20T12:00:00Z' }), 'America/New_York', NOW);

    expect(line).toBe(
      "Flow report: every 4 hours from 03:00, with the week's chart at 03:00. Set in Europe/Berlin time. Next post 07:00 today.",
    );
  });

  it('does not say it in the zone it was set in', () => {
    expect(flowLine(row(), 'Europe/Berlin', NOW)).not.toContain('Set in');
  });
});

describe('the fields of a schedule set in another zone', () => {
  it('are the stored ones in the reader\'s own zone', () => {
    expect(flowFieldsFromRow(row({ everyHours: 6, startsAt: '08:30' }), 'Europe/Berlin')).toEqual({
      everyHours: 6,
      from: '08:30',
    });
  });

  it('read the daily slot on the reader\'s clock off the next post', () => {
    // Berlin 09:00 is 03:00 in New York; the next post is the 13:00 Berlin slot.
    expect(flowFieldsFromRow(row({ nextPostAt: '2027-01-20T12:00:00Z' }), 'America/New_York')).toEqual({
      everyHours: 4,
      from: '03:00',
    });
  });

  it('read the daily slot when the next post is the daily one', () => {
    expect(flowFieldsFromRow(row({ nextPostAt: '2027-01-21T08:00:00Z', nextIsDaily: true }), 'America/New_York')).toEqual({
      everyHours: 4,
      from: '03:00',
    });
  });

  it('reach back across midnight', () => {
    // Berlin 01:00 start, 6 hourly; next post 01:00 Berlin = 00:00Z, which is 19:00 the day before in New York.
    expect(
      flowFieldsFromRow(row({ everyHours: 6, startsAt: '01:00', nextPostAt: '2027-01-21T00:00:00Z' }), 'America/New_York'),
    ).toEqual({ everyHours: 6, from: '19:00' });
  });
});

describe('whether the fields changed', () => {
  it('is false for the same fields and true for either one', () => {
    const a = { everyHours: 4, from: '09:00' };

    expect(flowChanged(a, { ...a })).toBe(false);
    expect(flowChanged(a, { ...a, everyHours: 6 })).toBe(true);
    expect(flowChanged(a, { ...a, from: '10:00' })).toBe(true);
  });
});

describe('the Next post line', () => {
  const zone = 'Europe/Berlin';

  it('words the server\'s answer on the reader\'s clock', () => {
    expect(nextFlowLine({ kind: 'ready', next: { nextPostAt: '2027-01-20T12:00:00Z', nextIsDaily: false } }, zone, NOW)).toBe(
      'Next post: 13:00 today.',
    );
  });

  it('says where the post carries the week\'s chart', () => {
    expect(nextFlowLine({ kind: 'ready', next: { nextPostAt: '2027-01-21T08:00:00Z', nextIsDaily: true } }, zone, NOW)).toBe(
      "Next post: 09:00 tomorrow, with the week's chart.",
    );
  });

  it('says what it is doing, and what it could not', () => {
    expect(nextFlowLine({ kind: 'loading' }, zone, NOW)).toBe('Next post: working it out…');
    expect(nextFlowLine({ kind: 'invalid' }, zone, NOW)).toBe('Next post: choose a time of day.');
    expect(nextFlowLine({ kind: 'failed' }, zone, NOW)).toBe('Could not work out the next post. You can still save.');
  });
});
