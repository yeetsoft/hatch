import { beforeEach, describe, expect, it, vi } from 'vitest';
import { HttpError } from './errors';
import {
  DEFAULT_READINESS_FIELDS,
  leaveOutAfterTick,
  leaveOutFrom,
  nextReadinessLine,
  nothingTicked,
  postReadiness,
  readinessChanged,
  readinessFieldsFromRow,
  readinessLine,
  removeReadiness,
  saveReadiness,
  tickedIn,
  type ReadinessFields,
} from './readinessSchedule';
import type { ChatReadinessScheduleRow, ReadinessArea, ReadinessProject } from '../types';

vi.mock('./clientLogger', () => ({ clientLogger: { info() {}, warn() {}, error() {} } }));

const client = vi.hoisted(() => ({
  putReadinessSchedule: vi.fn(),
  deleteReadinessSchedule: vi.fn(),
  postReadinessNow: vi.fn(),
}));
vi.mock('../api/client', () => client);

const area = (id: number, projectId: number, parentId: number | null = null): ReadinessArea =>
  ({ id, projectId, parentId, name: `Area ${id}` }) as ReadinessArea;

/* 10 with 11 and 12 under it, and 20 alone, in one project; 30 with 31 under it, in another. */
const spo: ReadinessProject = { id: 1, key: 'SPO', name: 'Spotlite', areas: [area(10, 1), area(11, 1, 10), area(12, 1, 10), area(20, 1)] };
const aer: ReadinessProject = { id: 2, key: 'AER', name: 'Aerial', areas: [area(30, 2), area(31, 2, 30)] };

const NOW = new Date('2027-01-20T12:00:00Z');
const ZONE = 'Europe/Berlin';

const row = (over: Partial<NonNullable<ChatReadinessScheduleRow['schedule']>> | null = {}): ChatReadinessScheduleRow => ({
  roomId: 5,
  channelName: 'general',
  workspaceId: 7,
  workspaceName: 'Acme',
  projects: ['SPO'],
  carriesOthers: false,
  schedule:
    over === null
      ? null
      : {
          every: 2,
          weekday: 'friday',
          at: '09:00',
          timeZone: ZONE,
          written: 'client',
          leaveOut: [],
          attachPdf: false,
          setBy: 'Someone',
          setAt: '2027-01-01T00:00:00Z',
          nextPostAt: '2027-01-29T08:00:00Z',
          since: '2027-01-15T08:00:00Z',
          ...over,
        },
});

beforeEach(() => vi.clearAllMocks());

describe('the readiness line on a card', () => {
  it('reads every 2 weeks, the day, the time, who it is for, the areas left out and the next post', () => {
    expect(readinessLine(row({ leaveOut: [11, 20] }), ZONE, NOW)).toBe(
      'Readiness: every 2 weeks on Friday at 09:00, written for the client, 2 areas left out. Next post Friday 29 January.',
    );
  });

  it('ends with the PDF where one is attached, after the areas left out', () => {
    expect(readinessLine(row({ leaveOut: [11, 20], attachPdf: true }), ZONE, NOW)).toBe(
      'Readiness: every 2 weeks on Friday at 09:00, written for the client, 2 areas left out, with the PDF. Next post Friday 29 January.',
    );
    expect(readinessLine(row({ attachPdf: true }), ZONE, NOW)).toBe(
      'Readiness: every 2 weeks on Friday at 09:00, written for the client, with the PDF. Next post Friday 29 January.',
    );
    expect(readinessLine(row(), ZONE, NOW)).not.toContain('PDF');
  });

  it('says 1 area left out in the singular', () => {
    expect(readinessLine(row({ leaveOut: [11] }), ZONE, NOW)).toContain('written for the client, 1 area left out.');
  });

  it('leaves the clause out where none is left out', () => {
    const line = readinessLine(row(), ZONE, NOW);

    expect(line).toBe('Readiness: every 2 weeks on Friday at 09:00, written for the client. Next post Friday 29 January.');
    expect(line).not.toContain('left out');
  });

  it('reads one week as every week and the team as written for the team', () => {
    expect(readinessLine(row({ every: 1, written: 'team' }), ZONE, NOW)).toContain('every week on Friday at 09:00, written for the team.');
  });

  it('counts the number saved', () => {
    expect(readinessLine(row({ leaveOut: [10, 11, 12, 20, 30] }), ZONE, NOW)).toContain('5 areas left out');
  });

  it('says where it was set in another zone, and shows the day and time on the reader\'s clock', () => {
    const line = readinessLine(row({ timeZone: 'America/New_York', at: '03:00' }), ZONE, NOW);

    expect(line).toContain('on Friday at 09:00,');
    expect(line).toContain('Set in America/New_York time.');
  });

  it('says no readiness post is scheduled where there is none', () => {
    expect(readinessLine(row(null), ZONE, NOW)).toBe('No readiness post is scheduled.');
  });
});

describe("the editor's next post line", () => {
  it('says the day, the time and where it reads what moved from', () => {
    const next = { nextPostAt: '2027-01-29T08:00:00Z', since: '2027-01-15T08:00:00Z' };

    expect(nextReadinessLine({ kind: 'ready', next }, ZONE, NOW)).toBe(
      'Next post: Friday 29 January at 09:00, covering what moved since 15 January.',
    );
  });

  it('says where it stands otherwise', () => {
    expect(nextReadinessLine({ kind: 'loading' }, ZONE, NOW)).toBe('Next post: working it out…');
    expect(nextReadinessLine({ kind: 'invalid' }, ZONE, NOW)).toBe('Next post: choose a time of day.');
    expect(nextReadinessLine({ kind: 'failed' }, ZONE, NOW)).toBe('Could not work out the next post. You can still save.');
  });
});

describe('the fields as the editor opens them', () => {
  it('opens a room with no schedule on the defaults: Client, every 2 weeks, every area', () => {
    const fields = readinessFieldsFromRow(row(null), ZONE, [spo]);

    expect(fields).toMatchObject({ every: 2, written: 'client', leaveOut: [] });
    expect(fields).toEqual(DEFAULT_READINESS_FIELDS);
  });

  it('leaves out the stored areas and every area under one', () => {
    expect(readinessFieldsFromRow(row({ leaveOut: [10, 20] }), ZONE, [spo]).leaveOut).toEqual([10, 11, 12, 20]);
  });

  it('keeps an area under another alone where only it is stored', () => {
    expect(leaveOutFrom([11], [spo])).toEqual([11]);
  });

  it('drops an id that is no area of a project the room carries, so a save never sends it', () => {
    expect(leaveOutFrom([30, 11, 999], [spo])).toEqual([11]);
  });

  it('opens with the PDF ticked where the schedule attaches it, and unticked where it does not', () => {
    expect(readinessFieldsFromRow(row({ attachPdf: true }), ZONE, [spo]).attachPdf).toBe(true);
    expect(readinessFieldsFromRow(row(), ZONE, [spo]).attachPdf).toBe(false);
    expect(readinessFieldsFromRow(row(null), ZONE, [spo]).attachPdf).toBe(false);
  });

  it('shows the stored fields in the reader\'s own zone as they are', () => {
    expect(readinessFieldsFromRow(row({ every: 4, written: 'team', at: '17:30' }), ZONE, [spo])).toMatchObject({
      ticked: true,
      every: 4,
      weekday: 'friday',
      at: '17:30',
      written: 'team',
    });
  });
});

describe('ticking the areas of a card', () => {
  it('starts with every area ticked', () => {
    expect([...tickedIn(spo, [])]).toEqual([10, 11, 12, 20]);
  });

  it('unticking an area unticks those under it', () => {
    expect(leaveOutAfterTick(spo, [], 10, false)).toEqual([10, 11, 12]);
  });

  it('unticks an area under another alone', () => {
    expect(leaveOutAfterTick(spo, [], 11, false)).toEqual([11]);
  });

  it('ticking an area under an unticked one ticks that one too', () => {
    expect(leaveOutAfterTick(spo, [10, 11, 12], 12, true)).toEqual([11]);
  });

  it('keeps what another project leaves out', () => {
    expect(leaveOutAfterTick(spo, [31], 20, false)).toEqual([20, 31]);
    expect(leaveOutAfterTick(aer, [20], 31, false)).toEqual([20, 31]);
  });

  it('is off while every area of every project is unticked, and not otherwise', () => {
    expect(nothingTicked([spo, aer], [10, 11, 12, 20, 30, 31])).toBe(true);
    expect(nothingTicked([spo, aer], [10, 11, 12, 20, 30])).toBe(false);
    expect(nothingTicked([spo], [])).toBe(false);
  });

  it('does not block where the room carries no area', () => {
    expect(nothingTicked([{ ...spo, areas: [] }], [])).toBe(false);
    expect(nothingTicked([], [])).toBe(false);
  });
});

describe('whether the fields changed', () => {
  const opened = (): ReadinessFields => readinessFieldsFromRow(row({ leaveOut: [20] }), ZONE, [spo]);

  it('is not changed as it opened', () => {
    expect(readinessChanged(opened(), opened())).toBe(false);
  });

  it('is changed by a field, or by an area', () => {
    expect(readinessChanged(opened(), { ...opened(), every: 4 })).toBe(true);
    expect(readinessChanged(opened(), { ...opened(), leaveOut: [] })).toBe(true);
    expect(readinessChanged(opened(), { ...opened(), leaveOut: [11, 20] })).toBe(true);
  });

  it('is changed by the tick for the PDF alone', () => {
    expect(readinessChanged(opened(), { ...opened(), attachPdf: true })).toBe(true);
  });

  it('is changed by saving a room that had none', () => {
    const none = readinessFieldsFromRow(row(null), ZONE, [spo]);

    expect(readinessChanged(none, { ...none, ticked: true })).toBe(true);
  });
});

describe('the three calls', () => {
  const fields: ReadinessFields = { ...DEFAULT_READINESS_FIELDS, ticked: true, written: 'team', every: 4, leaveOut: [11, 20] };

  it('saves the fields with the reader\'s zone and the areas left out', async () => {
    client.putReadinessSchedule.mockResolvedValue(row());

    await saveReadiness(5, fields, ZONE);

    expect(client.putReadinessSchedule).toHaveBeenCalledWith(5, {
      every: 4,
      weekday: 'friday',
      at: '09:00',
      timeZone: ZONE,
      written: 'team',
      leaveOut: [11, 20],
      attachPdf: false,
    });
  });

  it('saves and posts the tick for the PDF', async () => {
    client.putReadinessSchedule.mockResolvedValue(row());
    client.postReadinessNow.mockResolvedValue({ queued: true });

    await saveReadiness(5, { ...fields, attachPdf: true }, ZONE);
    await postReadiness(5, { ...fields, attachPdf: true }, ZONE);

    expect(client.putReadinessSchedule).toHaveBeenCalledWith(5, expect.objectContaining({ attachPdf: true }));
    expect(client.postReadinessNow).toHaveBeenCalledWith(5, expect.objectContaining({ attachPdf: true }));
  });

  it('lets a refused save through, with the server\'s sentence', async () => {
    client.putReadinessSchedule.mockRejectedValue(new Error('every must be 1, 2 or 4 weeks'));

    await expect(saveReadiness(5, fields, ZONE)).rejects.toThrow('every must be 1, 2 or 4 weeks');
  });

  it('removes the schedule, and only that', async () => {
    client.deleteReadinessSchedule.mockResolvedValue(undefined);

    await removeReadiness(5);

    expect(client.deleteReadinessSchedule).toHaveBeenCalledWith(5);
    expect(client.putReadinessSchedule).not.toHaveBeenCalled();
  });

  it('posts now with the fields, and says Queued', async () => {
    client.postReadinessNow.mockResolvedValue({ queued: true });

    expect(await postReadiness(5, fields, ZONE)).toBe('Queued');
    expect(client.postReadinessNow).toHaveBeenCalledWith(5, {
      written: 'team',
      every: 4,
      timeZone: ZONE,
      leaveOut: [11, 20],
      attachPdf: false,
    });
    expect(client.putReadinessSchedule).not.toHaveBeenCalled();
  });

  it('says why nothing was queued', async () => {
    client.postReadinessNow.mockResolvedValue({ queued: false, reason: 'No area in this room has a level yet.' });

    expect(await postReadiness(5, fields, ZONE)).toBe('No area in this room has a level yet.');
  });

  it('answers the error\'s own message where the post is refused', async () => {
    client.postReadinessNow.mockRejectedValue(new HttpError('leaveOut names an area that is not in a project this room carries: 9', 400));

    expect(await postReadiness(5, fields, ZONE)).toContain('leaveOut names an area');
  });
});
