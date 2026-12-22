import { beforeEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import {
  ReadinessScheduleRooms,
  postRooms,
  roomsSendable,
  saveRooms,
  type ReadinessRoom,
} from './ReadinessScheduleDialog';
import {
  NO_READINESS_ROOMS,
  readinessCarriesLine,
  readinessFieldsFromRow,
  readinessScopeSentence,
  type ReadinessFields,
} from '../lib/readinessSchedule';
import { HttpError } from '../lib/errors';
import type { ChatReadinessScheduleRow, ReadinessArea, ReadinessProject } from '../types';

/* No DOM runner: the rows are drawn from props, and Save's and Post's row logic is exported and called. What the dialog
   does on a screen is the driver case's to check. */

vi.mock('../lib/clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const client = vi.hoisted(() => ({
  putReadinessSchedule: vi.fn(),
  deleteReadinessSchedule: vi.fn(),
  postReadinessNow: vi.fn(),
  getReadinessNextPost: vi.fn(() => new Promise(() => {})),
}));
vi.mock('../api/client', () => client);

const area = (id: number, projectId: number, parentId: number | null = null): ReadinessArea =>
  ({ id, projectId, parentId, name: `Area ${id}` }) as ReadinessArea;

const spo: ReadinessProject = { id: 1, key: 'SPO', name: 'Spotlite', areas: [area(10, 1), area(11, 1, 10), area(20, 1)] };
const empty: ReadinessProject = { id: 2, key: 'EMP', name: 'Empty', areas: [] };

const NOW = new Date('2027-01-20T12:00:00Z');
const ZONE = 'Europe/Berlin';

const row = (roomId: number, channelName: string, scheduled: boolean, leaveOut: number[] = []): ChatReadinessScheduleRow => ({
  roomId,
  channelName,
  workspaceId: 7,
  workspaceName: 'Acme',
  projects: ['SPO'],
  carriesOthers: false,
  schedule: scheduled
    ? {
        every: 2,
        weekday: 'friday',
        at: '09:00',
        timeZone: ZONE,
        written: 'client',
        leaveOut,
        attachPdf: false,
        setBy: 'Someone',
        setAt: '2027-01-01T00:00:00Z',
        nextPostAt: '2027-01-29T08:00:00Z',
        since: '2027-01-15T08:00:00Z',
      }
    : null,
});

const rooms: ReadinessRoom[] = [
  { row: row(5, 'general', true, [11, 20]), projects: [spo] },
  { row: row(6, 'spotlite-updates', false), projects: [spo] },
];

const opened = (all: ReadinessRoom[]): Record<number, ReadinessFields> =>
  Object.fromEntries(all.map((r) => [r.row.roomId, readinessFieldsFromRow(r.row, ZONE, r.projects)]));

const draw = (fields: Record<number, ReadinessFields>, notes = {}) =>
  renderToStaticMarkup(
    <MemoryRouter>
      <ReadinessScheduleRooms
        rooms={rooms}
        fields={fields}
        notes={notes}
        nameOf={(key) => (key === 'SPO' ? 'Spotlite' : key)}
        zone={ZONE}
        now={NOW}
        onChange={() => {}}
      />
    </MemoryRouter>,
  );

beforeEach(() => vi.clearAllMocks());

describe('the rooms in the dialog', () => {
  it('ticks a room that has a schedule, with its fields, and leaves one without unticked and without them', () => {
    const html = draw(opened(rooms));

    expect(html).toContain('#general');
    expect(html).toContain('#spotlite-updates');
    const [first, second] = html.split('<li ').slice(1);
    expect(first).toContain('Areas, #general');
    expect(first.split('hatch-report-schedule__carries')[0]).toMatch(/checked=""/);
    expect(second.split('hatch-report-schedule__carries')[0]).not.toMatch(/checked=""/);
    expect(html).toContain('Areas, #general');
    expect(html).not.toContain('Areas, #spotlite-updates');
    expect(html).toContain('Carries Spotlite');
  });

  it('opens a saved schedule with its left-out areas unticked and the rest ticked', () => {
    const html = draw(opened(rooms));
    const group = html.slice(html.indexOf('Areas in Spotlite'));

    expect(group).toContain('Area 10');
    // 10 is ticked; 11 and 20 are left out.
    expect(group.match(/checked=""/g)).toHaveLength(1);
  });

  it('draws the tick for the PDF under Written for, named for its room, ticked as saved', () => {
    const fields = opened(rooms);
    const tickFor = (html: string) => html.match(/<input[^>]*aria-label="Attach the PDF, #general"[^>]*>/)?.[0];

    expect(tickFor(draw(fields))).not.toContain('checked=""');

    const html = draw({ ...fields, 5: { ...fields[5], attachPdf: true } });
    expect(tickFor(html)).toContain('checked=""');
    expect(html.indexOf('Written for, #general')).toBeLessThan(html.indexOf('Attach the PDF, #general'));
    expect(html.indexOf('Attach the PDF, #general')).toBeLessThan(html.indexOf('Areas, #general'));
    expect(html).not.toContain('Attach the PDF, #spotlite-updates');
  });

  it('says a ticked room with every area unticked needs one, and nothing is sendable', () => {
    const fields = opened(rooms);
    fields[5] = { ...fields[5], leaveOut: [10, 11, 20] };

    expect(draw(fields)).toContain('Tick at least one area.');
    expect(roomsSendable(rooms, fields)).toBe(false);
  });

  it('does not block a ticked room whose projects have no area yet', () => {
    const bare: ReadinessRoom[] = [{ row: row(8, 'new', false), projects: [empty] }];
    const fields = { 8: { ...opened(bare)[8], ticked: true } };

    expect(roomsSendable(bare, fields)).toBe(true);
  });

  it('shows a note under its room, red when it is a refusal', () => {
    const html = draw(opened(rooms), { 6: { text: 'Slack said no.', refused: true } });

    expect(html).toContain('hatch-report-schedule__note text-danger');
    expect(html).toContain('Slack said no.');
  });

  it('names what a room carries, with others where it carries more', () => {
    expect(readinessCarriesLine({ projects: ['SPO'], carriesOthers: true }, () => 'Spotlite')).toBe('Carries Spotlite and others');
    expect(readinessCarriesLine({ projects: [], carriesOthers: true })).toBe('Carries others');
  });
});

describe('the sentences', () => {
  it('says what a post is for the scope, and where the rooms come from', () => {
    const one = readinessScopeSentence([{ name: 'Spotlite' }], true);
    expect(one.lead).toContain('Where the areas of Spotlite stand when each post goes out');
    expect(one.tail).toBe('; a room carrying Spotlite is listed here.');

    const all = readinessScopeSentence([{ name: 'A' }, { name: 'B' }], false);
    expect(all.lead).toContain('every project');
    expect(all.tail).toContain('any project');
  });

  it('points the empty dialog at the Chat screen', () => {
    expect(NO_READINESS_ROOMS.lead).toContain('No room carries a project');
    expect(NO_READINESS_ROOMS.tail).toContain('where each is given the projects it carries');
  });
});

describe('Save', () => {
  it('sets a ticked room that changed, removes an unticked one that had a schedule, and leaves the rest', async () => {
    const initial = opened(rooms);
    const fields = {
      5: { ...initial[5], ticked: false },
      6: { ...initial[6], ticked: true, leaveOut: [20] },
    };
    client.putReadinessSchedule.mockResolvedValue({});
    client.deleteReadinessSchedule.mockResolvedValue(undefined);

    const results = await saveRooms(rooms, initial, fields, ZONE);

    expect(results.every((r) => r.text === null)).toBe(true);
    expect(client.deleteReadinessSchedule).toHaveBeenCalledWith(5);
    expect(client.putReadinessSchedule).toHaveBeenCalledTimes(1);
    expect(client.putReadinessSchedule).toHaveBeenCalledWith(
      6,
      expect.objectContaining({ every: 2, weekday: 'friday', at: '09:00', timeZone: ZONE, written: 'client', leaveOut: [20] }),
    );
  });

  it('saves the tick for the PDF where only it changed', async () => {
    const initial = opened(rooms);
    client.putReadinessSchedule.mockResolvedValue({});

    await saveRooms(rooms, initial, { ...initial, 5: { ...initial[5], attachPdf: true } }, ZONE);

    expect(client.putReadinessSchedule).toHaveBeenCalledTimes(1);
    expect(client.putReadinessSchedule).toHaveBeenCalledWith(5, expect.objectContaining({ attachPdf: true }));
  });

  it('writes nothing for a room that did not change', async () => {
    const initial = opened(rooms);

    expect(await saveRooms(rooms, initial, initial, ZONE)).toEqual([]);
    expect(client.putReadinessSchedule).not.toHaveBeenCalled();
    expect(client.deleteReadinessSchedule).not.toHaveBeenCalled();
  });

  it('answers the server\'s sentence for a refused room and the rest as taken', async () => {
    const initial = opened(rooms);
    const fields = { 5: { ...initial[5], at: '10:00' }, 6: { ...initial[6], ticked: true } };
    client.putReadinessSchedule.mockImplementation((id: number) =>
      id === 5 ? Promise.reject(new HttpError('That room carries no project.', 409)) : Promise.resolve({}),
    );

    const results = await saveRooms(rooms, initial, fields, ZONE);

    expect(results.find((r) => r.roomId === 5)?.text).toBe('That room carries no project.');
    expect(results.find((r) => r.roomId === 6)?.text).toBeNull();
  });
});

describe('Post one now', () => {
  it('posts to each ticked room, saves nothing, and says Queued or the reason under each', async () => {
    const fields = opened(rooms);
    fields[6] = { ...fields[6], ticked: true };
    client.postReadinessNow.mockImplementation((id: number) =>
      id === 5 ? Promise.resolve({ queued: true }) : Promise.resolve({ queued: false, reason: 'Slack is not connected.' }),
    );

    const notes = await postRooms(rooms, fields, ZONE);

    expect(client.postReadinessNow).toHaveBeenCalledTimes(2);
    expect(client.postReadinessNow).toHaveBeenCalledWith(5, {
      written: 'client',
      every: 2,
      timeZone: ZONE,
      leaveOut: [11, 20],
      attachPdf: false,
    });
    expect(client.putReadinessSchedule).not.toHaveBeenCalled();
    expect(client.deleteReadinessSchedule).not.toHaveBeenCalled();
    expect(notes[5]).toEqual({ text: 'Queued', refused: false });
    expect(notes[6]).toEqual({ text: 'Slack is not connected.', refused: true });
  });

  it('sends the tick for the PDF', async () => {
    const fields = opened(rooms);
    fields[5] = { ...fields[5], attachPdf: true };
    client.postReadinessNow.mockResolvedValue({ queued: true });

    await postRooms(rooms, fields, ZONE);

    expect(client.postReadinessNow).toHaveBeenCalledWith(5, expect.objectContaining({ attachPdf: true }));
  });

  it('posts to no unticked room', async () => {
    const fields = opened(rooms);
    fields[5] = { ...fields[5], ticked: false };

    expect(await postRooms(rooms, fields, ZONE)).toEqual({});
    expect(client.postReadinessNow).not.toHaveBeenCalled();
  });
});
