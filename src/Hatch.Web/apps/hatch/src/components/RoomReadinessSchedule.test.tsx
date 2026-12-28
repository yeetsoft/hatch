import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { RoomReadinessSchedule, type ReadinessScheduleState } from './RoomReadinessSchedule';
import { ReadinessScheduleFields } from './ReadinessScheduleFields';
import { DEFAULT_READINESS_FIELDS } from '../lib/readinessSchedule';
import type { ChatReadinessScheduleRow, ReadinessArea, ReadinessProject } from '../types';

/* No DOM runner: a static render shows the line and the controls before the editor opens. What the
   editor does is the driver case's to check. */

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const NOW = new Date('2027-01-20T12:00:00Z');

const row = (schedule: ChatReadinessScheduleRow['schedule'] = null): ChatReadinessScheduleRow => ({
  roomId: 5,
  channelName: 'general',
  workspaceId: 7,
  workspaceName: 'Acme',
  projects: ['SPO'],
  carriesOthers: false,
  schedule,
});

const scheduled = row({
  every: 2,
  weekday: 'friday',
  at: '09:00',
  timeZone: 'Europe/Berlin',
  written: 'client',
  leaveOut: [11, 20],
  attachPdf: false,
  setBy: 'Someone',
  setAt: '2027-01-01T00:00:00Z',
  nextPostAt: '2027-01-29T08:00:00Z',
  since: '2027-01-15T08:00:00Z',
});

const draw = (state: ReadinessScheduleState, over: { carriesNone?: boolean } = {}) =>
  renderToStaticMarkup(
    <RoomReadinessSchedule
      roomId={5}
      channelName="general"
      state={state}
      zone="Europe/Berlin"
      now={NOW}
      carriesNone={over.carriesNone ?? false}
      saving={false}
      areas={async () => []}
      onSave={async () => true}
      onRemove={async () => true}
      onPostNow={async () => 'Queued'}
    />,
  );

describe("a room's readiness schedule", () => {
  it('draws the line, with Edit and Post one now beside it', () => {
    const html = draw({ kind: 'read', row: scheduled });

    expect(html).toContain('aria-label="Readiness, #general"');
    expect(html).toContain(
      'Readiness: every 2 weeks on Friday at 09:00, written for the client, 2 areas left out. Next post Friday 29 January.',
    );
    expect(html).toContain('>Edit<');
    expect(html).toContain('>Post one now<');
    expect(html).not.toContain('Schedule readiness');
  });

  it('says the post comes with the PDF where the schedule attaches one', () => {
    const withPdf = { ...scheduled, schedule: { ...scheduled.schedule!, attachPdf: true } };

    expect(draw({ kind: 'read', row: withPdf })).toContain(
      'written for the client, 2 areas left out, with the PDF. Next post Friday 29 January.',
    );
    expect(draw({ kind: 'read', row: scheduled })).not.toContain('with the PDF');
  });

  it('says none is scheduled, and offers Schedule readiness', () => {
    const html = draw({ kind: 'read', row: row() });

    expect(html).toContain('No readiness post is scheduled.');
    expect(html).toContain('>Schedule readiness<');
    expect(html).toContain('>Post one now<');
    expect(html).not.toContain('>Edit<');
  });

  it('says a readiness post needs a project, and turns Schedule readiness off', () => {
    const html = draw({ kind: 'read', row: null }, { carriesNone: true });

    expect(html).toContain('A readiness post needs a project, and this room carries none.');
    expect(html).toMatch(/<button[^>]*disabled=""[^>]*>[^<]*Schedule readiness/);
    expect(html).not.toContain('Post one now');
  });

  it('says it could not read the schedule, and never that none is scheduled', () => {
    const html = draw({ kind: 'failed' });

    expect(html).toContain('Could not read the readiness schedule.');
    expect(html).not.toContain('No readiness post is scheduled.');
    expect(html).not.toContain('Post one now');
  });

  it('says it is reading while it reads', () => {
    expect(draw({ kind: 'loading' })).toContain('Reading the readiness schedule…');
  });

  it('names its buttons for the room', () => {
    const html = draw({ kind: 'read', row: scheduled });

    expect(html).toContain('aria-label="Edit, the readiness schedule for #general"');
    expect(html).toContain('aria-label="Post one now, the readiness post for #general"');
  });
});

describe("a room's readiness fields", () => {
  const area = (id: number, name: string, parentId: number | null = null): ReadinessArea =>
    ({ id, projectId: 1, parentId, name }) as ReadinessArea;
  const spo: ReadinessProject = { id: 1, key: 'SPO', name: 'Spotlite', areas: [area(10, 'Intake'), area(11, 'Alerts', 10)] };
  const bare: ReadinessProject = { id: 2, key: 'AER', name: 'Aerial', areas: [] };

  const fields = (projects: ReadinessProject[], leaveOut: number[] = [], attachPdf = false) =>
    renderToStaticMarkup(
      <MemoryRouter>
        <ReadinessScheduleFields
          roomId={5}
          room="#general"
          value={{ ...DEFAULT_READINESS_FIELDS, ticked: true, leaveOut, attachPdf }}
          projects={projects}
          onChange={() => {}}
          zone="Europe/Berlin"
          now={NOW}
        />
      </MemoryRouter>,
    );

  it('draws Every, On, At and Written for, named for the room', () => {
    const html = fields([spo]);

    for (const name of ['Every, #general', 'On, #general', 'At, #general', 'Written for, #general']) {
      expect(html).toContain(`aria-label="${name}"`);
    }
  });

  it('draws the tick for the PDF under Written for, named for the room, as the fields have it', () => {
    const tickOf = (html: string) => html.match(/<input[^>]*aria-label="Attach the PDF, #general"[^>]*>/)?.[0];
    const html = fields([spo]);

    expect(html).toContain('Attach the PDF, for people in the room who cannot sign in to Hatch');
    expect(html.indexOf('Written for, #general')).toBeLessThan(html.indexOf('Attach the PDF, #general'));
    expect(html.indexOf('Attach the PDF, #general')).toBeLessThan(html.indexOf('Areas, #general'));
    expect(tickOf(html)).not.toContain('checked=""');
    expect(tickOf(fields([spo], [], true))).toContain('checked=""');
  });

  it('draws one Areas fieldset for each project the room carries, in a group named for the room', () => {
    const html = fields([spo, bare]);

    expect(html).toContain('role="group" aria-label="Areas, #general"');
    expect(html).toContain('<legend>Areas in Spotlite</legend>');
    expect(html).toContain('<legend>Areas in Aerial</legend>');
    expect(html).toContain('This project has no area yet.');
  });

  it('draws an area under another set in, and ticks what is not left out', () => {
    const html = fields([spo], [11]);

    expect(html).toContain('hatch-readiness-download__area hatch-readiness-download__area--under');
    expect(html.match(/type="checkbox"[^>]*checked=""/g)).toHaveLength(1);
  });

  it('says why Save is off while every area is unticked', () => {
    expect(fields([spo], [10, 11])).toContain('Tick at least one area.');
    expect(fields([spo], [11])).not.toContain('Tick at least one area.');
  });

  it('does not stop a room whose projects have no area', () => {
    expect(fields([bare])).not.toContain('Tick at least one area.');
  });
});
