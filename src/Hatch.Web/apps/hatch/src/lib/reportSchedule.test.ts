import { describe, expect, it } from 'vitest';
import {
  DEFAULT_FIELDS,
  canSetSchedule,
  carriesLine,
  coversWords,
  lastPostLine,
  NEEDS_PROJECT,
  NO_SCHEDULE,
  scheduleLine,
  nextPostLine,
  nextPostWords,
  postedSentence,
  rowChanged,
  rowFromRoom,
  rowValid,
  scopeSentence,
  type RowFields,
} from './reportSchedule';
import type { ChatReportScheduleRow, Me } from '../types';

/* Every instant is shown in a zone handed in, so these cases do not depend on the machine's own. */

const row = (over: Partial<ChatReportScheduleRow> = {}): ChatReportScheduleRow => ({
  roomId: 1,
  channelName: 'spotlite-updates',
  workspaceId: 1,
  workspaceName: 'Acme',
  projects: ['SPO'],
  carriesOthers: false,
  changelog: true,
  questions: false,
  problems: false,
  schedule: null,
  lastPost: null,
  ...over,
});

const schedule = (over: Partial<NonNullable<ChatReportScheduleRow['schedule']>> = {}) => ({
  every: 2,
  weekday: 'friday',
  at: '09:00',
  timeZone: 'Europe/Berlin',
  writtenFor: 'team' as const,
  attachPdf: false,
  setBy: 'Someone',
  setAt: '2026-01-01T00:00:00Z',
  // Friday 29 January 2027, 09:00 in Berlin (+1).
  nextPostAt: '2027-01-29T08:00:00Z',
  nextCovers: { from: '2027-01-15T23:00:00Z', to: '2027-01-29T08:00:00Z' },
  ...over,
});

const NOW = new Date('2027-01-20T12:00:00Z');

describe('who may set a schedule', () => {
  const me = (over: Partial<Me>): Me => ({ kind: 'person', name: 'A', role: 'user', ...over }) as Me;

  it('is an admin, or the local person of a host with no sign-in', () => {
    expect(canSetSchedule(me({ role: 'admin' }))).toBe(true);
    expect(canSetSchedule(me({ kind: 'local', role: null }))).toBe(true);
  });

  it('is nobody else', () => {
    expect(canSetSchedule(me({ role: 'user' }))).toBe(false);
    expect(canSetSchedule(me({ kind: 'none', role: null }))).toBe(false);
    expect(canSetSchedule(me({ kind: 'key', role: null }))).toBe(false);
    expect(canSetSchedule(null)).toBe(false);
  });
});

describe('a row as it opens', () => {
  it('starts a room with no schedule unticked, on 2 weeks, Friday, 09:00 and Client', () => {
    expect(rowFromRoom(row(), 'Europe/Berlin')).toEqual({
      ticked: false,
      every: 2,
      weekday: 'friday',
      at: '09:00',
      writtenFor: 'client',
      attachPdf: false,
    });
    expect(DEFAULT_FIELDS.ticked).toBe(false);
  });

  it('ticks a room with a schedule and shows what it holds, in the zone it was set in', () => {
    const opened = rowFromRoom(row({ schedule: schedule({ every: 4, writtenFor: 'team' }) }), 'Europe/Berlin');

    expect(opened).toEqual({
      ticked: true,
      every: 4,
      weekday: 'friday',
      at: '09:00',
      writtenFor: 'team',
      attachPdf: false,
    });
  });

  it('carries the PDF tick, in the zone it was set in and in another', () => {
    const withPdf = row({ schedule: schedule({ attachPdf: true }) });

    expect(rowFromRoom(withPdf, 'Europe/Berlin').attachPdf).toBe(true);
    expect(rowFromRoom(withPdf, 'America/New_York').attachPdf).toBe(true);
    expect(rowFromRoom(row({ schedule: schedule() }), 'America/New_York').attachPdf).toBe(false);
  });

  it("shows a schedule set in another zone at the reader's own weekday and time", () => {
    // 09:00 Friday in Berlin is 03:00 Friday in New York, and 21:00 Friday in Auckland (+13).
    expect(rowFromRoom(row({ schedule: schedule() }), 'America/New_York')).toMatchObject({ weekday: 'friday', at: '03:00' });
    expect(rowFromRoom(row({ schedule: schedule() }), 'Pacific/Auckland')).toMatchObject({ weekday: 'friday', at: '21:00' });
    // 08:00Z on a Monday is 00:00 that Monday in Los Angeles (-8).
    const monday = schedule({ weekday: 'monday', nextPostAt: '2027-02-01T08:00:00Z' });
    expect(rowFromRoom(row({ schedule: monday }), 'America/Los_Angeles')).toMatchObject({ weekday: 'monday', at: '00:00' });
    // And one hour earlier it is still Sunday night.
    const earlier = schedule({ weekday: 'monday', nextPostAt: '2027-02-01T07:00:00Z' });
    expect(rowFromRoom(row({ schedule: earlier }), 'America/Los_Angeles')).toMatchObject({ weekday: 'sunday', at: '23:00' });
  });
});

describe('whether a row changed', () => {
  const held: RowFields = {
    ticked: true,
    every: 2,
    weekday: 'friday',
    at: '09:00',
    writtenFor: 'client',
    attachPdf: false,
  };

  it('is not changed when nobody touched it', () => {
    expect(rowChanged(held, { ...held })).toBe(false);
    expect(rowChanged(DEFAULT_FIELDS, { ...DEFAULT_FIELDS })).toBe(false);
  });

  it('is changed by any field of a ticked row, or by the tick', () => {
    expect(rowChanged(held, { ...held, every: 4 })).toBe(true);
    expect(rowChanged(held, { ...held, weekday: 'monday' })).toBe(true);
    expect(rowChanged(held, { ...held, at: '10:00' })).toBe(true);
    expect(rowChanged(held, { ...held, writtenFor: 'team' })).toBe(true);
    expect(rowChanged(held, { ...held, attachPdf: true })).toBe(true);
    expect(rowChanged(held, { ...held, ticked: false })).toBe(true);
    expect(rowChanged(DEFAULT_FIELDS, { ...DEFAULT_FIELDS, ticked: true })).toBe(true);
  });

  it('ignores the fields of a room that is not ticked and had no schedule', () => {
    expect(rowChanged(DEFAULT_FIELDS, { ...DEFAULT_FIELDS, every: 4 })).toBe(false);
    expect(rowChanged(DEFAULT_FIELDS, { ...DEFAULT_FIELDS, attachPdf: true })).toBe(false);
  });

  it('checks the time only of a ticked row', () => {
    expect(rowValid({ ...held, at: '' })).toBe(false);
    expect(rowValid({ ...held, at: '24:00' })).toBe(false);
    expect(rowValid({ ...held, at: '23:59' })).toBe(true);
    expect(rowValid({ ...held, ticked: false, at: '' })).toBe(true);
  });
});

describe('what a room carries', () => {
  it('names the projects and the switches that are on', () => {
    expect(carriesLine(row(), () => 'Spotlite')).toBe('Carries Spotlite · Changelog on');
    expect(carriesLine(row({ changelog: false }), () => 'Spotlite')).toBe('Carries Spotlite');
    expect(carriesLine(row({ questions: true, problems: true }), () => 'Spotlite')).toBe(
      'Carries Spotlite · Changelog on · Questions on · Problems on',
    );
  });

  it('says it carries others where the reader may not see them all', () => {
    expect(carriesLine(row({ carriesOthers: true }), () => 'Spotlite')).toBe('Carries Spotlite and others · Changelog on');
    expect(carriesLine(row({ projects: [], carriesOthers: true, changelog: false }))).toBe('Carries others');
  });

  it('falls back on the key where no name is known', () => {
    expect(carriesLine(row())).toBe('Carries SPO · Changelog on');
  });
});

describe('the next post, in words', () => {
  const next = { nextPostAt: '2027-01-29T08:00:00Z', nextCovers: { from: '2027-01-15T23:00:00Z', to: '2027-01-29T08:00:00Z' } };

  it("says the weekday, the day and the time on the reader's clock, and what it covers", () => {
    expect(nextPostWords(next, 'Europe/Berlin', NOW)).toBe('Friday 29 January at 09:00, covering 16 – 29 January');
  });

  it("moves with the reader's zone", () => {
    expect(nextPostWords(next, 'America/New_York', NOW)).toBe('Friday 29 January at 03:00, covering 15 – 29 January');
  });

  it('adds the year only where it is not this year', () => {
    expect(nextPostWords(next, 'Europe/Berlin', new Date('2026-12-01T00:00:00Z'))).toBe(
      'Friday 29 January 2027 at 09:00, covering 16 – 29 January 2027',
    );
  });

  it('says both months, and both years where it crosses one', () => {
    expect(coversWords(new Date('2027-01-26T23:00:00Z'), new Date('2027-02-08T08:00:00Z'), 'Europe/Berlin', NOW)).toBe(
      '27 January – 8 February',
    );
    expect(coversWords(new Date('2026-12-26T23:00:00Z'), new Date('2027-01-08T08:00:00Z'), 'Europe/Berlin', NOW)).toBe(
      '27 December 2026 – 8 January 2027',
    );
    expect(coversWords(new Date('2027-01-29T01:00:00Z'), new Date('2027-01-29T08:00:00Z'), 'Europe/Berlin', NOW)).toBe('29 January');
  });

  it('is the whole line, and says so while it is read, or where the read failed', () => {
    expect(nextPostLine({ kind: 'ready', next }, 'Europe/Berlin', NOW)).toBe(
      'Next post: Friday 29 January at 09:00, covering 16 – 29 January.',
    );
    expect(nextPostLine({ kind: 'loading' }, 'Europe/Berlin', NOW)).toMatch(/working it out/);
    expect(nextPostLine({ kind: 'failed' }, 'Europe/Berlin', NOW)).toMatch(/You can still save/);
    expect(nextPostLine({ kind: 'invalid' }, 'Europe/Berlin', NOW)).toMatch(/choose a time/i);
  });
});

describe("the dialog's sentences", () => {
  it('names the scope and where rooms come from', () => {
    const one = scopeSentence([{ name: 'Spotlite' }], true);
    expect(one.lead + 'Chat screen' + one.tail).toBe(
      'The Spotlite report, as it stands when each post goes out, covering the time since the last one. Rooms come from the Chat screen; a room carrying Spotlite is listed here.',
    );
  });

  it('says every project, or any of several', () => {
    const every = scopeSentence([{ name: 'A' }, { name: 'B' }], false);
    expect(every.lead).toMatch(/^The report for every project, as it stands/);
    expect(every.tail).toContain('any project');
    expect(scopeSentence([{ name: 'A' }, { name: 'B' }], true).tail).toContain('any of A and B');
  });

  it("says Queued, or the server's sentence", () => {
    expect(postedSentence({ queued: true })).toBe('Queued');
    expect(postedSentence({ queued: false, reason: 'Nothing to report.' })).toBe('Nothing to report.');
    expect(postedSentence({ queued: false })).toBe('Nothing was queued.');
  });
});

describe("a room's schedule, as one line on its card", () => {
  const set = (over = {}) => row({ schedule: schedule(over) });

  it('says how often, the day and time, who it is for, and the next post', () => {
    expect(scheduleLine(set({ writtenFor: 'client' }), 'Europe/Berlin', NOW)).toBe(
      'Progress report: every 2 weeks on Friday at 09:00, written for the client. Next post Friday 29 January.',
    );
  });

  it('says it is with the PDF, before the full stop, where the schedule attaches one', () => {
    expect(scheduleLine(set({ writtenFor: 'client', attachPdf: true }), 'Europe/Berlin', NOW)).toBe(
      'Progress report: every 2 weeks on Friday at 09:00, written for the client, with the PDF. Next post Friday 29 January.',
    );
    expect(scheduleLine(set({ attachPdf: true }), 'America/New_York', NOW)).toContain(
      'written for the team, with the PDF. Set in Europe/Berlin time.',
    );
    expect(scheduleLine(set(), 'Europe/Berlin', NOW)).not.toContain('with the PDF');
  });

  it('says every week for one, and the team where it is written for them', () => {
    expect(scheduleLine(set({ every: 1 }), 'Europe/Berlin', NOW)).toContain('every week on Friday');
    expect(scheduleLine(set({ every: 4 }), 'Europe/Berlin', NOW)).toContain('every 4 weeks on Friday');
    expect(scheduleLine(set(), 'Europe/Berlin', NOW)).toContain('written for the team.');
  });

  it("is on the reader's clock, and names the zone it was set in", () => {
    // 09:00 Berlin is 03:00 in New York, still Friday.
    const out = scheduleLine(set(), 'America/New_York', NOW);

    expect(out).toContain('on Friday at 03:00');
    expect(out).toContain('Set in Europe/Berlin time. Next post Friday 29 January.');
  });

  it('keeps quiet about the zone where the reader is in it', () => {
    expect(scheduleLine(set(), 'Europe/Berlin', NOW)).not.toContain('Set in');
  });

  it('adds the year only where the next post is not this year', () => {
    expect(scheduleLine(set(), 'Europe/Berlin', new Date('2026-12-30T12:00:00Z'))).toContain('Next post Friday 29 January 2027.');
  });

  it('says no report is scheduled where there is no schedule', () => {
    expect(scheduleLine(row(), 'Europe/Berlin', NOW)).toBe(NO_SCHEDULE);
    expect(NO_SCHEDULE).toBe('No progress report is scheduled.');
    expect(NEEDS_PROJECT).toBe('A progress report needs a project, and this room carries none.');
  });
});

describe('the last post', () => {
  it('says when it went out and what it covered', () => {
    const last = { at: '2027-01-15T08:00:00Z', covers: { from: '2027-01-01T23:00:00Z', to: '2027-01-15T08:00:00Z' } };

    expect(lastPostLine(last, 'Europe/Berlin', NOW)).toBe('Last post 15 January, covering 2 – 15 January.');
  });

  it('adds the year where it was not this one', () => {
    const last = { at: '2026-12-18T08:00:00Z', covers: { from: '2026-12-04T08:00:00Z', to: '2026-12-18T08:00:00Z' } };

    expect(lastPostLine(last, 'Europe/Berlin', NOW)).toBe('Last post 18 December 2026, covering 4 – 18 December 2026.');
  });
});
