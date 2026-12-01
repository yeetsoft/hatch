import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { RoomSchedule, type ScheduleState } from './RoomSchedule';
import type { ChatReportScheduleRow } from '../types';

/* No DOM runner: a static render shows the line and the control before the editor opens. What the
   editor does is the driver case's to check. */

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const NOW = new Date('2027-01-20T12:00:00Z');

const row = (over: Partial<ChatReportScheduleRow> = {}): ChatReportScheduleRow => ({
  roomId: 5,
  channelName: 'general',
  workspaceId: 7,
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

const scheduled = row({
  schedule: {
    every: 2,
    weekday: 'friday',
    at: '09:00',
    timeZone: 'Europe/Berlin',
    writtenFor: 'client',
    attachPdf: false,
    setBy: 'Someone',
    setAt: '2027-01-01T00:00:00Z',
    nextPostAt: '2027-01-29T08:00:00Z',
    nextCovers: { from: '2027-01-15T08:00:00Z', to: '2027-01-29T08:00:00Z' },
  },
});

const draw = (state: ScheduleState, over: { carriesNone?: boolean; zone?: string } = {}) =>
  renderToStaticMarkup(
    <RoomSchedule
      roomId={5}
      channelName="general"
      state={state}
      zone={over.zone ?? 'Europe/Berlin'}
      now={NOW}
      carriesNone={over.carriesNone ?? false}
      saving={false}
      onSave={async () => true}
      onRemove={async () => true}
    />,
  );

describe("a room's schedule on its card", () => {
  it('says what is scheduled and offers Edit', () => {
    const html = draw({ kind: 'read', row: scheduled });

    expect(html).toContain(
      'Progress report: every 2 weeks on Friday at 09:00, written for the client. Next post Friday 29 January.',
    );
    expect(html).toMatch(/>Edit</);
    expect(html).not.toContain('Schedule the report');
    expect(html).not.toContain('Last post');
  });

  it('says the report comes with the PDF where the schedule attaches one', () => {
    const withPdf = { ...scheduled, schedule: { ...scheduled.schedule!, attachPdf: true } };

    expect(draw({ kind: 'read', row: withPdf })).toContain(
      'written for the client, with the PDF. Next post Friday 29 January.',
    );
    expect(draw({ kind: 'read', row: scheduled })).not.toContain('with the PDF');
  });

  it('goes on to the last post where there has been one', () => {
    const last = { at: '2027-01-15T08:00:00Z', covers: { from: '2027-01-01T23:00:00Z', to: '2027-01-15T08:00:00Z' } };
    const html = draw({ kind: 'read', row: { ...scheduled, lastPost: last } });

    expect(html).toContain('Next post Friday 29 January. Last post 15 January, covering 2 – 15 January.');
  });

  it('says where the schedule was set in another zone', () => {
    expect(draw({ kind: 'read', row: scheduled }, { zone: 'America/New_York' })).toContain('Set in Europe/Berlin time.');
  });

  it('says none is scheduled, and offers Schedule the report', () => {
    const html = draw({ kind: 'read', row: row() });

    expect(html).toContain('No progress report is scheduled.');
    expect(html).toMatch(/>Schedule the report</);
    expect(html).not.toMatch(/>Edit</);
  });

  it('says a report needs a project, and turns Schedule the report off', () => {
    const html = draw({ kind: 'read', row: null }, { carriesNone: true });

    expect(html).toContain('A progress report needs a project, and this room carries none.');
    expect(html).toMatch(/disabled=""[^>]*>Schedule the report</);
    expect(html).not.toContain('No progress report is scheduled.');
  });

  it('never says nothing is scheduled where the read failed', () => {
    const html = draw({ kind: 'failed' });

    expect(html).toContain('Could not read the report schedule.');
    expect(html).not.toContain('No progress report is scheduled.');
    expect(html).not.toContain('>Schedule the report<');
    expect(html).not.toContain('>Edit<');
  });

  it('says it is reading while the read is out', () => {
    expect(draw({ kind: 'loading' })).toContain('Reading the report schedule…');
  });

  it('is named for its room, and so is each button', () => {
    const html = draw({ kind: 'read', row: scheduled });

    expect(html).toContain('role="group"');
    expect(html).toContain('aria-label="Progress report, #general"');
    expect(html).toContain('aria-label="Edit, the progress report schedule for #general"');
  });
});
