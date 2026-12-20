import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { RoomFlowSchedule, type FlowScheduleState } from './RoomFlowSchedule';
import type { ChatFlowScheduleRow } from '../types';

/* No DOM runner: a static render shows the line and the controls before the editor opens. What the
   editor does is the driver case's to check. */

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const NOW = new Date('2027-01-20T12:00:00Z');

const row = (schedule: ChatFlowScheduleRow['schedule'] = null): ChatFlowScheduleRow => ({
  roomId: 5,
  channelName: 'general',
  workspaceId: 7,
  workspaceName: 'Acme',
  projects: ['SPO'],
  carriesOthers: false,
  schedule,
});

const scheduled = row({
  everyHours: 4,
  startsAt: '09:00',
  timeZone: 'Europe/Berlin',
  setBy: 'Someone',
  setAt: '2027-01-01T00:00:00Z',
  nextPostAt: '2027-01-20T12:00:00Z',
  nextIsDaily: false,
});

const draw = (state: FlowScheduleState, over: { carriesNone?: boolean; zone?: string } = {}) =>
  renderToStaticMarkup(
    <RoomFlowSchedule
      roomId={5}
      channelName="general"
      state={state}
      zone={over.zone ?? 'Europe/Berlin'}
      now={NOW}
      carriesNone={over.carriesNone ?? false}
      saving={false}
      onSave={async () => true}
      onRemove={async () => true}
      onPostNow={async () => 'Queued'}
    />,
  );

describe("a room's flow schedule on its card", () => {
  it('says what is scheduled and offers Edit and Post one now', () => {
    const html = draw({ kind: 'read', row: scheduled });

    expect(html).toContain(
      "Flow report: every 4 hours from 09:00, with the week&#x27;s chart at 09:00. Next post 13:00 today.",
    );
    expect(html).toMatch(/>Edit</);
    expect(html).toContain('aria-label="Edit, the flow report schedule for #general"');
    expect(html).toMatch(/>Post one now</);
    expect(html).not.toContain('Schedule the flow report');
  });

  it('names the group for its room', () => {
    expect(draw({ kind: 'read', row: scheduled })).toContain('aria-label="Flow report, #general"');
  });

  it('says there is none, and offers to schedule one', () => {
    const html = draw({ kind: 'read', row: row() });

    expect(html).toContain('No flow report is scheduled.');
    expect(html).toContain('aria-label="Schedule the flow report, the flow report schedule for #general"');
    expect(html).toMatch(/>Schedule the flow report</);
    expect(html).not.toMatch(/>Edit</);
  });

  it('says where it was set in another zone', () => {
    expect(draw({ kind: 'read', row: scheduled }, { zone: 'America/New_York' })).toContain(
      'Set in Europe/Berlin time.',
    );
  });

  it('turns the schedule button off, and says why, where the room carries no project', () => {
    const html = draw({ kind: 'read', row: null }, { carriesNone: true });

    expect(html).toContain('A flow report needs a project, and this room carries none.');
    expect(html).toMatch(/disabled=""[^>]*>Schedule the flow report</);
    expect(html).not.toMatch(/>Post one now</);
  });

  it('says it could not read the schedule, never that none is set, and offers nothing', () => {
    const html = draw({ kind: 'failed' });

    expect(html).toContain('Could not read the flow schedule.');
    expect(html).not.toContain('No flow report is scheduled.');
    expect(html).not.toMatch(/>Post one now</);
  });

  it('says it is reading while it reads', () => {
    expect(draw({ kind: 'loading' })).toContain('Reading the flow schedule…');
  });
});
