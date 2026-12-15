import { IDBFactory } from 'fake-indexeddb';
import { describe, expect, it, vi } from 'vitest';
import { openKeepDb } from './db';
import { createKeep } from './keep';
import { createHatch, fakeSession, hatchSays } from './testKit';

const AT = Date.UTC(2026, 11, 5, 9, 14);
const STARTED = new Date(AT - 60 * 60_000).toISOString();
const minutesAgo = (n: number) => new Date(AT - n * 60_000).toISOString();

async function aPhone() {
  const hatch = createHatch();
  const factory = new IDBFactory();
  const session = fakeSession();
  const reach = { online: true };
  const keep = createKeep({
    fetch: hatch.fetch,
    indexedDB: factory,
    session,
    now: () => new Date(AT),
    onLine: () => reach.online,
  });
  hatch.hold('AAA', 'a1');
  await keep.refresh();
  const stored = async () => {
    const db = await openKeepDb(factory);
    const value = await db.readMeta('workSession');
    db.close();
    return value;
  };
  return { hatch, factory, keep, reach, stored, session };
}

describe('the work session on the phone', () => {
  it('is none where the phone has not been told of one', async () => {
    const { keep } = await aPhone();

    expect(await keep.workSession()).toBeNull();
    expect(keep.workSessionCard()).toBeNull();
  });

  describe('clocking in', () => {
    it('holds the session Hatch answers with, and tells screens at once', async () => {
      const { keep, stored, hatch } = await aPhone();
      const listener = vi.fn();
      keep.subscribe(listener);

      expect(await keep.clockIn()).toEqual({ kind: 'ok' });

      const held = { id: 'ws-1', startedAt: hatch.state.running!.startedAt };
      expect(await keep.workSession()).toEqual(held);
      expect(await stored()).toEqual(held);
      expect(listener).toHaveBeenCalled();
    });

    it('sends the start given, and an empty body otherwise', async () => {
      const { keep, hatch } = await aPhone();

      await keep.clockIn(STARTED);

      expect(hatch.worked.at(-1)).toMatchObject({ method: 'POST', path: '/api/me/work-sessions/clock-in', body: { startedAt: STARTED } });
      expect(await keep.workSession()).toEqual({ id: 'ws-1', startedAt: STARTED });

      const other = await aPhone();
      await other.keep.clockIn();
      expect(other.hatch.worked.at(-1)?.body).toEqual({});
    });

    it('does nothing with no signal: nothing is sent, queued or held', async () => {
      const { keep, reach, hatch, stored } = await aPhone();
      reach.online = false;
      const before = hatch.worked.length;

      expect(await keep.clockIn()).toEqual({ kind: 'needs-signal' });

      expect(hatch.worked.length).toBe(before);
      expect(await keep.readChanges()).toEqual([]);
      expect(await stored()).toBeNull();
    });

    it('does nothing where the call is lost on the way', async () => {
      const { keep, hatch, stored } = await aPhone();
      hatch.state.answers.set('POST /api/me/work-sessions/clock-in', () => {
        throw new TypeError('Failed to fetch');
      });

      expect(await keep.clockIn()).toEqual({ kind: 'needs-signal' });
      expect(await stored()).toBeNull();
    });

    it('answers the sentence of a refusal and changes nothing', async () => {
      const { keep, hatch, stored } = await aPhone();
      hatch.state.answers.set('POST /api/me/work-sessions/clock-in', () => hatchSays(409, 'That would run into another session.'));

      expect(await keep.clockIn(STARTED)).toEqual({ kind: 'refused', sentence: 'That would run into another session.' });

      expect(await keep.workSession()).toBeNull();
      expect(await stored()).toBeNull();
    });

    it('is signed out where Hatch does not know who is asking', async () => {
      const { keep, hatch } = await aPhone();
      hatch.state.answers.set('POST /api/me/work-sessions/clock-in', () => hatchSays(401));

      expect(await keep.clockIn()).toEqual({ kind: 'signed-out' });
      expect(keep.signedOut()).toBe(true);
    });

    it('is a failure where the answer is not a session', async () => {
      const { keep, hatch } = await aPhone();
      hatch.state.answers.set('POST /api/me/work-sessions/clock-in', () => hatchSays(200, { session: { nonsense: true } }));

      expect(await keep.clockIn()).toEqual({ kind: 'failed' });
      expect(await keep.workSession()).toBeNull();
    });

    it('puts away the card of an earlier session', async () => {
      const { keep } = await aPhone();
      await keep.clockIn(STARTED);
      await keep.clockOut();
      expect(keep.workSessionCard()).not.toBeNull();

      await keep.clockIn();

      expect(keep.workSessionCard()).toBeNull();
    });
  });

  describe('clocking out', () => {
    it('clears the held session and keeps the ended one as the card', async () => {
      const { keep, stored } = await aPhone();
      await keep.clockIn(STARTED);
      const listener = vi.fn();
      keep.subscribe(listener);

      expect(await keep.clockOut()).toEqual({ kind: 'ok' });

      expect(await keep.workSession()).toBeNull();
      expect(await stored()).toBeNull();
      expect(keep.workSessionCard()).toMatchObject({ id: 'ws-1', startedAt: STARTED });
      expect(listener).toHaveBeenCalled();
    });

    it('sends `endedAt` where one is given', async () => {
      const { keep, hatch } = await aPhone();
      await keep.clockIn(STARTED);
      const endedAt = minutesAgo(30);

      await keep.clockOut(endedAt);

      expect(hatch.worked.at(-1)).toMatchObject({ path: '/api/me/work-sessions/clock-out', body: { endedAt } });
      expect(keep.workSessionCard()).toEqual({ id: 'ws-1', startedAt: STARTED, endedAt });
    });

    it('does nothing with no signal, and the session stays held', async () => {
      const { keep, reach, hatch, stored } = await aPhone();
      await keep.clockIn(STARTED);
      reach.online = false;
      const before = hatch.worked.length;

      expect(await keep.clockOut()).toEqual({ kind: 'needs-signal' });

      expect(hatch.worked.length).toBe(before);
      expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      expect(keep.workSessionCard()).toBeNull();
    });

    it('answers the sentence of a refusal and changes nothing', async () => {
      const { keep, hatch, stored } = await aPhone();
      await keep.clockIn(STARTED);
      hatch.state.answers.set('POST /api/me/work-sessions/clock-out', () => hatchSays(409, 'Say when this session ended.'));

      expect(await keep.clockOut()).toEqual({ kind: 'refused', sentence: 'Say when this session ended.' });

      expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      expect(keep.workSessionCard()).toBeNull();
    });
  });

  describe('moving the start and the end', () => {
    it('moves the start of the running session, and the phone counts from the new one', async () => {
      const { keep, hatch, stored } = await aPhone();
      await keep.clockIn(minutesAgo(1));
      const earlier = minutesAgo(90);

      expect(await keep.moveWorkStart(earlier)).toEqual({ kind: 'ok' });

      expect(hatch.worked.at(-1)).toMatchObject({ method: 'PATCH', path: '/api/me/work-sessions/ws-1', body: { startedAt: earlier } });
      expect(await stored()).toEqual({ id: 'ws-1', startedAt: earlier });
    });

    it('does not call Hatch to move a start where nothing runs', async () => {
      const { keep, hatch } = await aPhone();
      const before = hatch.worked.length;

      expect(await keep.moveWorkStart(STARTED)).toEqual({ kind: 'failed' });
      expect(hatch.worked.length).toBe(before);
    });

    it('answers the sentence of a refusal to move the start, and changes nothing', async () => {
      const { keep, hatch, stored } = await aPhone();
      await keep.clockIn(STARTED);
      hatch.state.answers.set('PATCH /api/me/work-sessions/ws-1', () => hatchSays(409, 'That would run into another session.'));

      expect(await keep.moveWorkStart(minutesAgo(180))).toEqual({ kind: 'refused', sentence: 'That would run into another session.' });
      expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
    });

    it('does nothing with no signal to move the start', async () => {
      const { keep, reach, hatch } = await aPhone();
      await keep.clockIn(STARTED);
      reach.online = false;
      const before = hatch.worked.length;

      expect(await keep.moveWorkStart(minutesAgo(180))).toEqual({ kind: 'needs-signal' });
      expect(hatch.worked.length).toBe(before);
    });

    it('moves the end of the session on the card', async () => {
      const { keep, hatch } = await aPhone();
      await keep.clockIn(STARTED);
      await keep.clockOut();
      const earlier = minutesAgo(20);

      expect(await keep.moveWorkEnd(earlier)).toEqual({ kind: 'ok' });

      expect(hatch.worked.at(-1)).toMatchObject({ method: 'PATCH', body: { endedAt: earlier } });
      expect(keep.workSessionCard()).toEqual({ id: 'ws-1', startedAt: STARTED, endedAt: earlier });
    });

    it('does nothing with no signal to move the end, and the card stands', async () => {
      const { keep, reach, hatch } = await aPhone();
      await keep.clockIn(STARTED);
      await keep.clockOut();
      const card = keep.workSessionCard();
      reach.online = false;
      const before = hatch.worked.length;

      expect(await keep.moveWorkEnd(minutesAgo(20))).toEqual({ kind: 'needs-signal' });
      expect(hatch.worked.length).toBe(before);
      expect(keep.workSessionCard()).toEqual(card);
    });

    it('answers the sentence of a refusal to move the end, and the card stands', async () => {
      const { keep, hatch } = await aPhone();
      await keep.clockIn(STARTED);
      await keep.clockOut();
      const card = keep.workSessionCard();
      hatch.state.answers.set('PATCH /api/me/work-sessions/ws-1', () => hatchSays(400, 'A session ends no earlier than it starts.'));

      expect(await keep.moveWorkEnd(minutesAgo(20))).toEqual({ kind: 'refused', sentence: 'A session ends no earlier than it starts.' });
      expect(keep.workSessionCard()).toEqual(card);
    });

    it('does not call Hatch to move an end where no session has just ended', async () => {
      const { keep, hatch } = await aPhone();
      const before = hatch.worked.length;

      expect(await keep.moveWorkEnd(minutesAgo(20))).toEqual({ kind: 'failed' });
      expect(hatch.worked.length).toBe(before);
    });
  });

  describe('Done', () => {
    it('puts the card away, and tells screens', async () => {
      const { keep } = await aPhone();
      await keep.clockIn(STARTED);
      await keep.clockOut();
      const listener = vi.fn();
      keep.subscribe(listener);

      keep.doneWithSession();

      expect(keep.workSessionCard()).toBeNull();
      expect(listener).toHaveBeenCalled();
    });
  });

  describe('a refresh', () => {
    it('brings a session another device started, with no reload', async () => {
      const { keep, hatch } = await aPhone();
      expect(await keep.workSession()).toBeNull();

      hatch.state.running = { id: 'ws-9', startedAt: STARTED, endedAt: null, entries: [] };
      await keep.refresh();

      expect(await keep.workSession()).toEqual({ id: 'ws-9', startedAt: STARTED });
    });

    it('takes the session away where another device ended it', async () => {
      const { keep, hatch, stored } = await aPhone();
      await keep.clockIn(STARTED);
      expect(await keep.workSession()).not.toBeNull();

      hatch.state.running = null;
      await keep.refresh();

      expect(await keep.workSession()).toBeNull();
      expect(await stored()).toBeNull();
    });

    it('asks Hatch which session runs, once, with the rest of the refresh', async () => {
      const { keep, hatch } = await aPhone();
      hatch.calls.length = 0;

      await keep.refresh();

      expect(hatch.callsTo('/api/me/work-sessions/running')).toHaveLength(1);
    });

    it('leaves the copy as it was where the read fails or cannot be read', async () => {
      const { keep, hatch } = await aPhone();
      await keep.clockIn(STARTED);

      hatch.state.answers.set('GET /api/me/work-sessions/running', () => hatchSays(500));
      await keep.refresh();
      expect(await keep.workSession()).toEqual({ id: 'ws-1', startedAt: STARTED });

      hatch.state.answers.set('GET /api/me/work-sessions/running', () => hatchSays(200, { session: 'nonsense' }));
      await keep.refresh();
      expect(await keep.workSession()).toEqual({ id: 'ws-1', startedAt: STARTED });

      hatch.state.answers.set('GET /api/me/work-sessions/running', () => hatchSays(403, 'Peck is off.'));
      await keep.refresh();
      expect(await keep.workSession()).toEqual({ id: 'ws-1', startedAt: STARTED });
    });
  });

  describe('signing out', () => {
    it('clears the session the phone holds, and does not tell Hatch it ended', async () => {
      const { keep, hatch, factory } = await aPhone();
      await keep.clockIn(STARTED);

      await keep.signOut();

      // The whole database is deleted, so the key goes with it.
      const db = await openKeepDb(factory);
      expect(await db.readMeta('workSession')).toBeUndefined();
      db.close();
      expect(await keep.workSession()).toBeNull();
      // The session keeps running in Hatch.
      expect(hatch.worked.filter((one) => one.path.endsWith('clock-out'))).toEqual([]);
      expect(hatch.state.running).not.toBeNull();
    });

    it('clears the card of an ended session', async () => {
      const { keep } = await aPhone();
      await keep.clockIn(STARTED);
      await keep.clockOut();
      expect(keep.workSessionCard()).not.toBeNull();

      await keep.signOut();

      expect(keep.workSessionCard()).toBeNull();
    });

    it('holds no session for a phone signed out, whatever Hatch says', async () => {
      const { keep, hatch } = await aPhone();
      await keep.signOut();
      hatch.state.running = { id: 'ws-9', startedAt: STARTED, endedAt: null, entries: [] };

      expect(await keep.workSession()).toBeNull();
    });
  });

  describe('notes', () => {
    const ENTRIES = '/api/me/work-sessions/ws-1/entries';
    const aNote = (id: string, minutes: number, text: string, kind = 'note') => ({ id, kind, at: minutesAgo(minutes), text });
    const clockedIn = async () => {
      const phone = await aPhone();
      await phone.keep.clockIn(STARTED);
      return phone;
    };
    /** Every body sent to the entries route, answered by the script or not. */
    const sentNotes = (hatch: { fetch: { mock: { calls: unknown[][] } } }) =>
      hatch.fetch.mock.calls
        .filter(([path]) => path === ENTRIES)
        .map(([, init]) => JSON.parse(String((init as RequestInit).body)) as { id: string; text: string });
    const draftOnDisk = async (factory: IDBFactory) => {
      const db = await openKeepDb(factory);
      const value = await db.readMeta('noteDraft');
      db.close();
      return value;
    };

    it('reads the notes of the session running, oldest first, from Hatch', async () => {
      const { keep, hatch } = await clockedIn();
      hatch.state.running!.entries.push(aNote('n1', 30, 'First'), aNote('n2', 10, 'Second'));

      expect(await keep.workNotes()).toEqual({
        kind: 'ok',
        notes: [
          { id: 'n1', at: Date.parse(minutesAgo(30)), text: 'First' },
          { id: 'n2', at: Date.parse(minutesAgo(10)), text: 'Second' },
        ],
        tickets: [],
        lines: [],
      });
      expect(hatch.callsTo('/api/me/work-sessions/running').length).toBeGreaterThan(0);
    });

    it('carries the tickets the notes name, read beside the notes', async () => {
      const { keep, hatch } = await clockedIn();
      hatch.state.answers.set('GET /api/me/work-sessions/running', () =>
        hatchSays(200, {
          session: {
            id: 'ws-1',
            startedAt: STARTED,
            endedAt: null,
            entries: [aNote('n1', 20, 'Worked HA-12')],
            tickets: [{ key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false }, null],
          },
        }),
      );

      expect(await keep.workNotes()).toEqual({
        kind: 'ok',
        notes: [{ id: 'n1', at: Date.parse(minutesAgo(20)), text: 'Worked HA-12' }],
        lines: [],
        tickets: [{ key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false }],
      });
    });

    it('reads the todo lines of the session running beside its notes', async () => {
      const { keep, hatch } = await clockedIn();
      const todo = { key: 'ML-3', title: 'Fix the door', listKey: 'ML', listName: 'Home' };
      hatch.state.running!.entries.push(
        aNote('n1', 30, 'First'),
        { id: 'l1', kind: 'todo_made', at: minutesAgo(20), text: null, todo: null },
        { id: 'l2', kind: 'todo_done', at: minutesAgo(10), text: null, todo },
      );

      expect(await keep.workNotes()).toEqual({
        kind: 'ok',
        notes: [{ id: 'n1', at: Date.parse(minutesAgo(30)), text: 'First' }],
        lines: [
          { id: 'l1', kind: 'todo_made', at: Date.parse(minutesAgo(20)), todo: null },
          { id: 'l2', kind: 'todo_done', at: Date.parse(minutesAgo(10)), todo },
        ],
        tickets: [],
      });
    });

    it('says none where Hatch says no session runs', async () => {
      const { keep, hatch } = await clockedIn();
      hatch.state.running = null;

      expect(await keep.workNotes()).toEqual({ kind: 'none' });
    });

    it('needs signal to read the notes, and asks nothing', async () => {
      const { keep, reach, hatch } = await clockedIn();
      reach.online = false;
      const before = hatch.calls.length;

      expect(await keep.workNotes()).toEqual({ kind: 'needs-signal' });
      expect(hatch.calls.length).toBe(before);
    });

    it('needs signal where the call is lost on the way', async () => {
      const { keep, hatch } = await clockedIn();
      hatch.state.answers.set('GET /api/me/work-sessions/running', () => {
        throw new TypeError('Failed to fetch');
      });

      expect(await keep.workNotes()).toEqual({ kind: 'needs-signal' });
    });

    it('is signed out where Hatch does not know who is asking', async () => {
      const { keep, hatch } = await clockedIn();
      hatch.state.answers.set('GET /api/me/work-sessions/running', () => hatchSays(401));

      expect(await keep.workNotes()).toEqual({ kind: 'signed-out' });
      expect(keep.signedOut()).toBe(true);
    });

    it('fails where Hatch fails, or the answer has no entries', async () => {
      const { keep, hatch } = await clockedIn();
      hatch.state.answers.set('GET /api/me/work-sessions/running', () => hatchSays(500));
      expect(await keep.workNotes()).toEqual({ kind: 'failed' });

      hatch.state.answers.set('GET /api/me/work-sessions/running', () => hatchSays(200, { session: { id: 'ws-1', startedAt: STARTED, endedAt: null } }));
      expect(await keep.workNotes()).toEqual({ kind: 'failed' });

      hatch.state.answers.set('GET /api/me/work-sessions/running', () => hatchSays(200, { session: { id: 'ws-1', startedAt: STARTED, endedAt: null, entries: 'none' } }));
      expect(await keep.workNotes()).toEqual({ kind: 'failed' });
    });

    it('drops entries of another kind and entries that cannot be read', async () => {
      const { keep, hatch } = await clockedIn();
      hatch.state.answers.set('GET /api/me/work-sessions/running', () =>
        hatchSays(200, {
          session: {
            id: 'ws-1',
            startedAt: STARTED,
            endedAt: null,
            entries: [
              aNote('n1', 20, 'Kept'),
              aNote('n2', 19, 'A line of a todo', 'todo'),
              { id: 'n3', kind: 'note', at: 'not a time', text: 'No time' },
              { id: 'n4', kind: 'note', at: minutesAgo(18) },
              { kind: 'note', at: minutesAgo(17), text: 'No id' },
              { id: 5, kind: 'note', at: minutesAgo(16), text: 'Id is a number' },
              null,
              'text',
            ],
          },
        }),
      );

      expect(await keep.workNotes()).toEqual({
        kind: 'ok',
        notes: [{ id: 'n1', at: Date.parse(minutesAgo(20)), text: 'Kept' }],
        lines: [],
        tickets: [],
      });
    });

    describe('attaching a file', () => {
      const UPLOAD = '/api/attachments';
      const stored = { id: 'a1', fileName: 'door.png', contentType: 'image/png', size: 5, createdAt: '2026-12-05T10:00:00Z' };
      const file = () => new Blob(['hello'], { type: 'image/png' });
      /** What was posted to the attachments route: its path and the form, which names no project. */
      const uploads = (hatch: { fetch: { mock: { calls: unknown[][] } } }) =>
        hatch.fetch.mock.calls.filter(([path]) => String(path).startsWith(UPLOAD)).map(([path, init]) => ({ path: String(path), form: (init as RequestInit).body as FormData }));

      it('posts the file under its name with no project, and answers what Hatch stored', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${UPLOAD}`, () => hatchSays(200, stored));

        const outcome = await keep.uploadAttachment(file(), 'door.png');

        expect(outcome).toEqual({ kind: 'ok', attachment: { id: 'a1', fileName: 'door.png', contentType: 'image/png' } });
        const sent = uploads(hatch);
        expect(sent).toHaveLength(1);
        expect(sent[0].path).toBe(UPLOAD);
        expect(sent[0].form).toBeInstanceOf(FormData);
        expect((sent[0].form.get('file') as File).name).toBe('door.png');
      });

      it('needs signal, and sends nothing', async () => {
        const { keep, reach, hatch } = await clockedIn();
        reach.online = false;

        expect(await keep.uploadAttachment(file(), 'door.png')).toEqual({ kind: 'needs-signal' });
        expect(uploads(hatch)).toEqual([]);
      });

      it('needs signal where the call is lost', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${UPLOAD}`, () => {
          throw new TypeError('Failed to fetch');
        });

        expect(await keep.uploadAttachment(file(), 'door.png')).toEqual({ kind: 'needs-signal' });
      });

      it('answers the sentence of a refusal', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${UPLOAD}`, () => hatchSays(400, 'that file is empty'));

        expect(await keep.uploadAttachment(file(), 'door.png')).toEqual({ kind: 'refused', sentence: 'that file is empty' });
      });

      it('is signed out where Hatch does not know who is asking', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${UPLOAD}`, () => hatchSays(401));

        expect(await keep.uploadAttachment(file(), 'door.png')).toEqual({ kind: 'signed-out' });
        expect(keep.signedOut()).toBe(true);
      });

      it('is a failure where the answer is not an attachment', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${UPLOAD}`, () => hatchSays(200, { nonsense: true }));

        expect(await keep.uploadAttachment(file(), 'door.png')).toEqual({ kind: 'failed' });
      });

      it('holds nothing of the file, and leaves the draft alone', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${UPLOAD}`, () => hatchSays(200, stored));
        await keep.setNoteDraft('Fixed the door');

        await keep.uploadAttachment(file(), 'door.png');

        expect(await keep.readChanges()).toEqual([]);
        expect(await keep.noteDraft()).toBe('Fixed the door');
      });
    });

    describe('saving one', () => {
      it('sends the id and the trimmed text, answers the note Hatch wrote, and holds nothing of it', async () => {
        const { keep, hatch, factory } = await clockedIn();
        const before = hatch.worked.length;

        const outcome = await keep.addNote('  Fixed the door  ');

        expect(outcome).toMatchObject({ kind: 'ok', note: { text: 'Fixed the door' } });
        const sent = hatch.worked.slice(before).filter((one) => one.method === 'POST');
        expect(sent).toHaveLength(1);
        expect(sent[0].path).toBe(ENTRIES);
        expect(sent[0].body).toMatchObject({ text: 'Fixed the door' });
        expect((sent[0].body as { id: string }).id).toMatch(/^[0-9a-f-]{36}$/);
        expect(hatch.state.running!.entries).toHaveLength(1);
        expect(await keep.readChanges()).toEqual([]);
        // Nothing of the note is on the phone once it is saved.
        expect(await draftOnDisk(factory)).toBeNull();
      });

      it('clears the draft, and does not tell screens: the text is the box own', async () => {
        const { keep } = await clockedIn();
        await keep.setNoteDraft('Fixed the door');
        expect(await keep.noteDraft()).toBe('Fixed the door');

        await keep.addNote('Fixed the door');

        expect(await keep.noteDraft()).toBe('');
      });

      it('sends nothing for a blank note', async () => {
        const { keep, hatch } = await clockedIn();
        const before = hatch.worked.length;

        expect(await keep.addNote('   \n ')).toEqual({ kind: 'failed' });
        expect(hatch.worked.length).toBe(before);
      });

      it('sends nothing where no session is held', async () => {
        const { keep, hatch } = await aPhone();

        expect(await keep.addNote('Fixed the door')).toEqual({ kind: 'failed' });
        expect(hatch.worked.filter((one) => one.path.endsWith('/entries'))).toEqual([]);
      });

      it('needs signal, sends nothing and keeps the draft', async () => {
        const { keep, reach, hatch } = await clockedIn();
        await keep.setNoteDraft('Fixed the door');
        reach.online = false;
        const before = hatch.worked.length;

        expect(await keep.addNote('Fixed the door')).toEqual({ kind: 'needs-signal' });

        expect(hatch.worked.length).toBe(before);
        expect(await keep.noteDraft()).toBe('Fixed the door');
        expect(await keep.readChanges()).toEqual([]);
      });

      it('needs signal where the call is lost, and keeps the draft', async () => {
        const { keep, hatch } = await clockedIn();
        await keep.setNoteDraft('Fixed the door');
        hatch.state.answers.set(`POST ${ENTRIES}`, () => {
          throw new TypeError('Failed to fetch');
        });

        expect(await keep.addNote('Fixed the door')).toEqual({ kind: 'needs-signal' });
        expect(await keep.noteDraft()).toBe('Fixed the door');
      });

      it('answers the sentence of a refusal and keeps the draft', async () => {
        const { keep, hatch } = await clockedIn();
        await keep.setNoteDraft('Fixed the door');
        hatch.state.answers.set(`POST ${ENTRIES}`, () => hatchSays(409, 'That session has ended.'));

        expect(await keep.addNote('Fixed the door')).toEqual({ kind: 'refused', sentence: 'That session has ended.' });
        expect(await keep.noteDraft()).toBe('Fixed the door');
      });

      it('is signed out where Hatch does not know who is asking, and keeps the draft', async () => {
        const { keep, hatch } = await clockedIn();
        await keep.setNoteDraft('Fixed the door');
        hatch.state.answers.set(`POST ${ENTRIES}`, () => hatchSays(401));

        expect(await keep.addNote('Fixed the door')).toEqual({ kind: 'signed-out' });
        expect(keep.signedOut()).toBe(true);
      });

      it('fails where the answer is not a note, and keeps the draft', async () => {
        const { keep, hatch } = await clockedIn();
        await keep.setNoteDraft('Fixed the door');
        hatch.state.answers.set(`POST ${ENTRIES}`, () => hatchSays(200, { entry: { id: 'x', kind: 'todo', at: STARTED, text: 'a' } }));

        expect(await keep.addNote('Fixed the door')).toEqual({ kind: 'failed' });
        expect(await keep.noteDraft()).toBe('Fixed the door');
      });

      it('sends the same id again after an answer was lost, so Hatch writes one note', async () => {
        const { keep, hatch } = await clockedIn();
        // Hatch writes the note, and the answer never arrives.
        hatch.state.answers.set(`POST ${ENTRIES}`, () => {
          const sent = sentNotes(hatch).at(-1)!;
          hatch.state.running!.entries.push({ id: sent.id, kind: 'note', at: new Date().toISOString(), text: sent.text });
          throw new TypeError('Failed to fetch');
        });
        expect(await keep.addNote('Fixed the door')).toEqual({ kind: 'needs-signal' });
        const first = sentNotes(hatch)[0].id;
        hatch.state.answers.delete(`POST ${ENTRIES}`);

        const outcome = await keep.addNote('Fixed the door');

        expect(outcome).toMatchObject({ kind: 'ok', note: { id: first, text: 'Fixed the door' } });
        expect(sentNotes(hatch).map((one) => one.id)).toEqual([first, first]);
        expect(hatch.state.running!.entries).toHaveLength(1);
      });

      it('keeps the id across spaces round the text', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${ENTRIES}`, () => {
          throw new TypeError('Failed to fetch');
        });
        await keep.addNote('Fixed the door');
        const first = sentNotes(hatch)[0].id;
        hatch.state.answers.delete(`POST ${ENTRIES}`);

        await keep.addNote('Fixed the door  ');

        expect(sentNotes(hatch).map((one) => one.id)).toEqual([first, first]);
      });

      it('keeps the id where the draft is written again with the same text', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${ENTRIES}`, () => {
          throw new TypeError('Failed to fetch');
        });
        await keep.addNote('Fixed the door');
        hatch.state.answers.delete(`POST ${ENTRIES}`);

        await keep.setNoteDraft('Fixed the door');
        await keep.addNote('Fixed the door');

        const ids = sentNotes(hatch).map((one) => one.id);
        expect(ids[1]).toBe(ids[0]);
      });

      it('makes a new id for text that was edited after a failed save', async () => {
        const { keep, hatch } = await clockedIn();
        hatch.state.answers.set(`POST ${ENTRIES}`, () => {
          throw new TypeError('Failed to fetch');
        });
        await keep.addNote('Fixed the door');
        const first = sentNotes(hatch)[0].id;
        hatch.state.answers.delete(`POST ${ENTRIES}`);

        // Typing in the box is what changes the draft; a save of other text is a new note either way.
        await keep.setNoteDraft('Fixed the door and the window');
        await keep.addNote('Fixed the door and the window');

        const second = sentNotes(hatch)[1].id;
        expect(second).not.toBe(first);
        expect(hatch.state.running!.entries).toHaveLength(1);
        expect(hatch.state.running!.entries[0].text).toBe('Fixed the door and the window');
      });
    });

    describe('the draft', () => {
      it('is empty where nothing was typed, and where no session is held', async () => {
        const phone = await aPhone();
        expect(await phone.keep.noteDraft()).toBe('');

        await phone.keep.setNoteDraft('Typed');
        expect(await phone.keep.noteDraft()).toBe('');
      });

      it('is kept on the phone, and read again by a phone opened after', async () => {
        const { keep, factory, hatch } = await clockedIn();

        await keep.setNoteDraft('Half a thought');

        expect(await keep.noteDraft()).toBe('Half a thought');
        expect(await draftOnDisk(factory)).toMatchObject({ session: 'ws-1', text: 'Half a thought' });
        const other = createKeep({ fetch: hatch.fetch, indexedDB: factory, session: fakeSession(), now: () => new Date(AT), onLine: () => true });
        expect(await other.noteDraft()).toBe('Half a thought');
      });

      it('does not tell screens: it is the box own text', async () => {
        const { keep } = await clockedIn();
        const listener = vi.fn();
        keep.subscribe(listener);

        await keep.setNoteDraft('Half a thought');

        expect(listener).not.toHaveBeenCalled();
      });

      it('is none where the text is blank', async () => {
        const { keep, factory } = await clockedIn();
        await keep.setNoteDraft('Half a thought');

        await keep.setNoteDraft('  ');

        expect(await keep.noteDraft()).toBe('');
        expect(await draftOnDisk(factory)).toBeNull();
      });

      it('belongs to the session it was typed in: another session starts with an empty box', async () => {
        const { keep, hatch } = await clockedIn();
        await keep.setNoteDraft('Half a thought');
        await keep.clockOut();
        hatch.state.running = null;

        await keep.clockIn();
        hatch.state.running!.id = 'ws-2';
        await keep.refresh();

        expect(await keep.workSession()).toMatchObject({ id: 'ws-2' });
        expect(await keep.noteDraft()).toBe('');
      });

      it('is gone with a sign-out', async () => {
        const { keep, factory } = await clockedIn();
        await keep.setNoteDraft('Half a thought');

        await keep.signOut();

        expect(await draftOnDisk(factory)).toBeUndefined();
        expect(await keep.noteDraft()).toBe('');
      });

      it('is gone where another person signs in on the phone', async () => {
        const { keep, factory } = await clockedIn();
        await keep.setNoteDraft('Half a thought');

        expect(await keep.clearForNewPerson()).toBe(true);

        expect(await draftOnDisk(factory)).toBeUndefined();
      });

      it('is not brought back by a write queued before the save that cleared it', async () => {
        const { keep } = await clockedIn();

        // Not awaited: the writes are asked for in this order, and the chain keeps it.
        void keep.setNoteDraft('Fixed the');
        void keep.setNoteDraft('Fixed the door');
        const saved = keep.addNote('Fixed the door');
        await saved;

        expect(await keep.noteDraft()).toBe('');
      });

      it('keeps what was typed while a save was out, since a save only clears its own', async () => {
        const { keep, hatch } = await clockedIn();
        await keep.setNoteDraft('Fixed the door');
        hatch.state.answers.set(`POST ${ENTRIES}`, async () => {
          await keep.setNoteDraft('Fixed the door, and then');
          const sent = sentNotes(hatch).at(-1)!;
          return hatchSays(200, { entry: { id: sent.id, kind: 'note', at: new Date().toISOString(), text: sent.text } });
        });

        expect(await keep.addNote('Fixed the door')).toMatchObject({ kind: 'ok' });

        expect(await keep.noteDraft()).toBe('Fixed the door, and then');
      });
    });
  });

  describe('a session of its own', () => {
    const URL1 = '/api/me/work-sessions/ws-1';
    const ENTRIES = `${URL1}/entries`;
    /** A phone with a session that ran an hour, ended, and one note in it. */
    const anEndedOne = async () => {
      const phone = await aPhone();
      await phone.keep.clockIn(STARTED);
      await phone.keep.clockOut(minutesAgo(0));
      phone.keep.doneWithSession();
      phone.hatch.state.ended!.entries.push({ id: 'n1', kind: 'note', at: minutesAgo(30), text: 'First' });
      return phone;
    };
    const unsent = (hatch: { worked: { method: string; path: string }[] }, before: number) => expect(hatch.worked.length).toBe(before);

    describe('reading it', () => {
      it('answers the session as the Time page reads one, with its notes, hours and purpose', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.ended!.purpose = 'Fixing the door';

        expect(await keep.readSession('ws-1')).toEqual({
          kind: 'ok',
          session: {
            id: 'ws-1',
            startedAt: Date.parse(STARTED),
            endedAt: Date.parse(minutesAgo(0)),
            purpose: 'Fixing the door',
            notes: [{ id: 'n1', at: Date.parse(minutesAgo(30)), text: 'First' }],
            tickets: [],
            lines: [],
            seconds: 3600,
            hours: 1,
            focus: null,
          },
        });
        expect(hatch.worked.at(-1)).toMatchObject({ method: 'GET', path: URL1 });
      });

      it('reads a running session, with no end, seconds or hours', async () => {
        const { keep } = await aPhone();
        await keep.clockIn(STARTED);

        expect(await keep.readSession('ws-1')).toMatchObject({ kind: 'ok', session: { endedAt: null, seconds: null, hours: null, purpose: null } });
      });

      it('says missing where Hatch has no session by that id', async () => {
        const { keep } = await aPhone();

        expect(await keep.readSession('nope')).toEqual({ kind: 'missing' });
      });

      it('needs signal, and asks nothing', async () => {
        const { keep, reach, hatch } = await anEndedOne();
        reach.online = false;
        const before = hatch.worked.length;

        expect(await keep.readSession('ws-1')).toEqual({ kind: 'needs-signal' });
        unsent(hatch, before);
      });

      it('needs signal where the call is lost on the way', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set(`GET ${URL1}`, () => Promise.reject(new TypeError('Failed to fetch')));

        expect(await keep.readSession('ws-1')).toEqual({ kind: 'needs-signal' });
      });

      it('is signed out where Hatch does not know who is asking', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set(`GET ${URL1}`, () => hatchSays(401));

        expect(await keep.readSession('ws-1')).toEqual({ kind: 'signed-out' });
      });

      it('fails where Hatch fails or the answer is not a session', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set(`GET ${URL1}`, () => hatchSays(500));
        expect(await keep.readSession('ws-1')).toEqual({ kind: 'failed' });

        hatch.state.answers.set(`GET ${URL1}`, () => hatchSays(200, { session: { id: 'ws-1' } }));
        expect(await keep.readSession('ws-1')).toEqual({ kind: 'failed' });
      });
    });

    describe('saving it', () => {
      it('sends only what is given, and answers the session Hatch wrote', async () => {
        const { keep, hatch } = await anEndedOne();
        const earlier = minutesAgo(90);

        const saved = await keep.saveSession('ws-1', { startedAt: earlier });

        expect(hatch.worked.at(-1)).toMatchObject({ method: 'PATCH', path: URL1, body: { startedAt: earlier } });
        expect(Object.keys(hatch.worked.at(-1)!.body as object)).toEqual(['startedAt']);
        expect(saved).toMatchObject({ kind: 'ok', session: { startedAt: Date.parse(earlier), seconds: 5400, hours: 1.5 } });
      });

      it('sets and clears the purpose', async () => {
        const { keep } = await anEndedOne();

        expect(await keep.saveSession('ws-1', { purpose: 'Fixing the door' })).toMatchObject({ kind: 'ok', session: { purpose: 'Fixing the door' } });
        expect(await keep.saveSession('ws-1', { purpose: '' })).toMatchObject({ kind: 'ok', session: { purpose: null } });
      });

      it('tells screens the copy moved', async () => {
        const { keep } = await anEndedOne();
        const listener = vi.fn();
        keep.subscribe(listener);

        await keep.saveSession('ws-1', { purpose: 'x' });

        expect(listener).toHaveBeenCalled();
      });

      it('moves the start the phone counts from, where it is the running session that was saved', async () => {
        const { keep, stored } = await aPhone();
        await keep.clockIn(STARTED);
        const earlier = minutesAgo(180);

        expect(await keep.saveSession('ws-1', { startedAt: earlier })).toMatchObject({ kind: 'ok' });

        expect(await stored()).toEqual({ id: 'ws-1', startedAt: earlier });
        expect(await keep.workSession()).toEqual({ id: 'ws-1', startedAt: earlier });
      });

      it('leaves the held start alone for a purpose only', async () => {
        const { keep, stored } = await aPhone();
        await keep.clockIn(STARTED);

        await keep.saveSession('ws-1', { purpose: 'Planning' });

        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });

      it('stops holding a running session that the save ended', async () => {
        const { keep, stored } = await aPhone();
        await keep.clockIn(STARTED);

        expect(await keep.saveSession('ws-1', { endedAt: minutesAgo(5) })).toMatchObject({ kind: 'ok', session: { endedAt: Date.parse(minutesAgo(5)) } });

        expect(await stored()).toBeNull();
        expect(await keep.workSession()).toBeNull();
      });

      it('keeps the card of the session in step with its new times', async () => {
        const { keep } = await aPhone();
        await keep.clockIn(STARTED);
        await keep.clockOut();
        const earlier = minutesAgo(200);

        await keep.saveSession('ws-1', { startedAt: earlier });

        expect(keep.workSessionCard()).toMatchObject({ id: 'ws-1', startedAt: earlier });
      });

      it('leaves the card alone where another session was saved', async () => {
        const { keep, hatch } = await aPhone();
        await keep.clockIn(STARTED);
        await keep.clockOut();
        const card = keep.workSessionCard();
        hatch.state.answers.set('PATCH /api/me/work-sessions/other', () => hatchSays(200, { session: { id: 'other', startedAt: STARTED, endedAt: minutesAgo(5), purpose: null, entries: [], seconds: 3300, hours: 0.92 } }));

        await keep.saveSession('other', { purpose: 'x' });

        expect(keep.workSessionCard()).toEqual(card);
      });

      it('needs signal, sends nothing and changes nothing held', async () => {
        const { keep, reach, hatch, stored } = await aPhone();
        await keep.clockIn(STARTED);
        reach.online = false;
        const before = hatch.worked.length;

        expect(await keep.saveSession('ws-1', { startedAt: minutesAgo(180) })).toEqual({ kind: 'needs-signal' });

        unsent(hatch, before);
        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });

      it.each([
        ['an overlap', 409, 'That would run into the session that ran from 08:00 to 09:30.'],
        ['a time Hatch will not take', 400, 'A session cannot run for more than 24 hours.'],
      ])('answers the sentence of %s, and changes nothing held', async (_, status, sentence) => {
        const { keep, hatch, stored } = await aPhone();
        await keep.clockIn(STARTED);
        hatch.state.answers.set(`PATCH ${URL1}`, () => hatchSays(status, sentence));

        expect(await keep.saveSession('ws-1', { startedAt: minutesAgo(900) })).toEqual({ kind: 'refused', sentence });

        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });

      it('is signed out where Hatch does not know who is asking', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set(`PATCH ${URL1}`, () => hatchSays(401));

        expect(await keep.saveSession('ws-1', { purpose: 'x' })).toEqual({ kind: 'signed-out' });
      });

      it('fails where the answer is not a session, and holds nothing of it', async () => {
        const { keep, hatch, stored } = await aPhone();
        await keep.clockIn(STARTED);
        hatch.state.answers.set(`PATCH ${URL1}`, () => hatchSays(200, { session: { id: 'ws-1' } }));

        expect(await keep.saveSession('ws-1', { startedAt: minutesAgo(180) })).toEqual({ kind: 'failed' });

        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });
    });

    describe('adding one after the fact', () => {
      const START = minutesAgo(300);
      const END = minutesAgo(240);
      /** The sessions this phone has posted: the reads a refresh makes are none of them. */
      const posted = (hatch: { worked: { method: string; path: string; body: unknown }[] }) => hatch.worked.filter((call) => call.method === 'POST' && call.path === '/api/me/work-sessions');
      const add = { id: 'made-1', startedAt: START, endedAt: END, purpose: ' Wiring ', notes: [{ text: ' first ', at: minutesAgo(270) }, { text: 'last' }] };

      it("posts the whole session in one body, with its own id and the phone's offset, and answers the session written", async () => {
        const { keep, hatch } = await aPhone();
        const listener = vi.fn();
        keep.subscribe(listener);

        const outcome = await keep.addSession(add);

        expect(outcome).toMatchObject({ kind: 'ok', session: { id: 'made-1', startedAt: Date.parse(START), endedAt: Date.parse(END), purpose: 'Wiring' } });
        expect(posted(hatch)).toEqual([
          {
            method: 'POST',
            path: '/api/me/work-sessions',
            body: {
              id: 'made-1',
              startedAt: START,
              endedAt: END,
              purpose: 'Wiring',
              notes: [{ text: ' first ', at: minutesAgo(270) }, { text: 'last' }],
              // `0 -`, not a bare minus: at UTC a bare minus is -0, which `toEqual` tells from 0.
              offsetMinutes: 0 - new Date(START).getTimezoneOffset(),
            },
          },
        ]);
        expect(listener).toHaveBeenCalled();
      });

      it('sends no purpose where there is none, and leaves a blank note out', async () => {
        const { keep, hatch } = await aPhone();

        await keep.addSession({ id: 'made-2', startedAt: START, endedAt: END, purpose: '  ', notes: [{ text: '   ' }, { text: 'kept' }] });

        expect(posted(hatch)[0].body).toEqual(expect.objectContaining({ notes: [{ text: 'kept' }] }));
        expect(posted(hatch)[0].body).not.toHaveProperty('purpose');
      });

      it('writes one session where the same id is sent again, and answers it', async () => {
        const { keep, hatch } = await aPhone();

        await keep.addSession(add);
        const again = await keep.addSession(add);

        expect(again).toMatchObject({ kind: 'ok', session: { id: 'made-1' } });
        expect(hatch.state.added).toHaveLength(1);
      });

      it('holds nothing of the session running, and changes none', async () => {
        const { keep, stored } = await aPhone();
        await keep.clockIn(STARTED);

        await keep.addSession(add);

        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });

      it('needs signal, sends nothing and queues nothing', async () => {
        const { keep, reach, hatch } = await aPhone();
        reach.online = false;

        expect(await keep.addSession(add)).toEqual({ kind: 'needs-signal' });

        expect(posted(hatch)).toEqual([]);
        reach.online = true;
        expect(posted(hatch)).toEqual([]);
      });

      it.each([
        ['an overlap', 409, 'this would run into the session that started 2026-12-05 08:00 and ended 2026-12-05 09:30'],
        ['an end ahead of the clock', 400, 'a session cannot end in the future'],
      ])('answers the sentence of %s', async (_, status, sentence) => {
        const { keep, hatch } = await aPhone();
        hatch.state.answers.set('POST /api/me/work-sessions', () => hatchSays(status, sentence));

        expect(await keep.addSession(add)).toEqual({ kind: 'refused', sentence });
      });

      it('is signed out where Hatch does not know who is asking', async () => {
        const { keep, hatch } = await aPhone();
        hatch.state.answers.set('POST /api/me/work-sessions', () => hatchSays(401));

        expect(await keep.addSession(add)).toEqual({ kind: 'signed-out' });
      });

      it('fails where the answer is not a session', async () => {
        const { keep, hatch } = await aPhone();
        hatch.state.answers.set('POST /api/me/work-sessions', () => hatchSays(201, { session: { id: 'made-1' } }));

        expect(await keep.addSession(add)).toEqual({ kind: 'failed' });
      });
    });

    describe('deleting it', () => {
      it('sends a DELETE, tells screens, and answers ok on the 204', async () => {
        const { keep, hatch } = await anEndedOne();
        const listener = vi.fn();
        keep.subscribe(listener);

        expect(await keep.deleteSession('ws-1')).toEqual({ kind: 'ok' });

        expect(hatch.worked.at(-1)).toMatchObject({ method: 'DELETE', path: URL1 });
        expect(listener).toHaveBeenCalled();
        expect(await keep.readSession('ws-1')).toEqual({ kind: 'missing' });
      });

      it('clears the clock the phone holds where it is the running session that went', async () => {
        const { keep, stored } = await aPhone();
        await keep.clockIn(STARTED);

        expect(await keep.deleteSession('ws-1')).toEqual({ kind: 'ok' });

        expect(await stored()).toBeNull();
        expect(await keep.workSession()).toBeNull();
      });

      it('puts away the card of the session that went', async () => {
        const { keep } = await aPhone();
        await keep.clockIn(STARTED);
        await keep.clockOut();

        await keep.deleteSession('ws-1');

        expect(keep.workSessionCard()).toBeNull();
      });

      it('leaves the clock held where another session was deleted', async () => {
        const { keep, hatch, stored } = await aPhone();
        await keep.clockIn(STARTED);
        hatch.state.answers.set('DELETE /api/me/work-sessions/other', () => hatchSays(204));

        expect(await keep.deleteSession('other')).toEqual({ kind: 'ok' });

        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });

      it('needs signal, sends nothing and holds what it held', async () => {
        const { keep, reach, hatch, stored } = await aPhone();
        await keep.clockIn(STARTED);
        reach.online = false;
        const before = hatch.worked.length;

        expect(await keep.deleteSession('ws-1')).toEqual({ kind: 'needs-signal' });

        unsent(hatch, before);
        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });

      it('answers the sentence of a refusal, and holds what it held', async () => {
        const { keep, hatch, stored } = await aPhone();
        await keep.clockIn(STARTED);
        hatch.state.answers.set(`DELETE ${URL1}`, () => hatchSays(409, 'That session cannot be deleted.'));

        expect(await keep.deleteSession('ws-1')).toEqual({ kind: 'refused', sentence: 'That session cannot be deleted.' });

        expect(await stored()).toEqual({ id: 'ws-1', startedAt: STARTED });
      });

      it('fails on a 500 and is signed out on a 401', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set(`DELETE ${URL1}`, () => hatchSays(500));
        expect(await keep.deleteSession('ws-1')).toEqual({ kind: 'failed' });

        hatch.state.answers.set(`DELETE ${URL1}`, () => hatchSays(401));
        expect(await keep.deleteSession('ws-1')).toEqual({ kind: 'signed-out' });
      });
    });

    describe('its notes', () => {
      it('adds one to an ended session at the time given, with an id of its own', async () => {
        const { keep, hatch } = await anEndedOne();
        const at = minutesAgo(45);

        const added = await keep.addNoteAt('ws-1', { text: '  Late note  ', at, id: 'n2' });

        expect(hatch.worked.at(-1)).toMatchObject({ method: 'POST', path: ENTRIES });
        expect(JSON.parse(String(hatch.fetch.mock.calls.at(-1)![1]!.body))).toEqual({ id: 'n2', text: 'Late note', at });
        expect(added).toEqual({ kind: 'ok', note: { id: 'n2', at: Date.parse(at), text: 'Late note' } });
      });

      it('makes an id where none is given', async () => {
        const { keep, hatch } = await anEndedOne();

        await keep.addNoteAt('ws-1', { text: 'x', at: minutesAgo(40) });

        expect(JSON.parse(String(hatch.fetch.mock.calls.at(-1)![1]!.body)).id).toMatch(/^[0-9a-f-]{36}$/);
      });

      it('sends the same id again after a lost answer, so Hatch writes one note', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set(`POST ${ENTRIES}`, () => Promise.reject(new TypeError('Failed to fetch')));
        expect(await keep.addNoteAt('ws-1', { text: 'x', at: minutesAgo(40), id: 'n2' })).toEqual({ kind: 'needs-signal' });
        hatch.state.answers.delete(`POST ${ENTRIES}`);

        await keep.addNoteAt('ws-1', { text: 'x', at: minutesAgo(40), id: 'n2' });
        await keep.addNoteAt('ws-1', { text: 'x', at: minutesAgo(40), id: 'n2' });

        expect(hatch.state.ended!.entries.filter((entry) => entry.id === 'n2')).toHaveLength(1);
      });

      it('sends nothing for a blank note', async () => {
        const { keep, hatch } = await anEndedOne();
        const before = hatch.worked.length;

        expect(await keep.addNoteAt('ws-1', { text: '   ', at: minutesAgo(40) })).toEqual({ kind: 'failed' });
        unsent(hatch, before);
      });

      it('does not touch the draft of the session running', async () => {
        const { keep } = await aPhone();
        await keep.clockIn(STARTED);
        await keep.setNoteDraft('Half written');

        await keep.addNoteAt('ws-1', { text: 'Another', at: minutesAgo(5) });

        expect(await keep.noteDraft()).toBe('Half written');
      });

      it('needs signal and answers the sentence of a refusal for an add', async () => {
        const { keep, reach, hatch } = await anEndedOne();
        hatch.state.answers.set(`POST ${ENTRIES}`, () => hatchSays(400, 'A note lies within its session.'));
        expect(await keep.addNoteAt('ws-1', { text: 'x', at: minutesAgo(900) })).toEqual({ kind: 'refused', sentence: 'A note lies within its session.' });

        reach.online = false;
        expect(await keep.addNoteAt('ws-1', { text: 'x', at: minutesAgo(40) })).toEqual({ kind: 'needs-signal' });
      });

      it('fails where the answer is not a note', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set(`POST ${ENTRIES}`, () => hatchSays(200, { entry: { id: 'n2' } }));

        expect(await keep.addNoteAt('ws-1', { text: 'x', at: minutesAgo(40) })).toEqual({ kind: 'failed' });
      });

      it('changes the text and the time of one, sending only what changed', async () => {
        const { keep, hatch } = await anEndedOne();

        const changed = await keep.changeNote('ws-1', 'n1', { text: 'First, reworded' });

        expect(hatch.worked.at(-1)).toMatchObject({ method: 'PATCH', path: `${ENTRIES}/n1`, body: { text: 'First, reworded' } });
        expect(Object.keys(hatch.worked.at(-1)!.body as object)).toEqual(['text']);
        expect(changed).toEqual({ kind: 'ok', note: { id: 'n1', at: Date.parse(minutesAgo(30)), text: 'First, reworded' } });

        const later = minutesAgo(20);
        expect(await keep.changeNote('ws-1', 'n1', { at: later })).toMatchObject({ kind: 'ok', note: { at: Date.parse(later), text: 'First, reworded' } });
      });

      it('answers the sentence of a refusal to change one, and needs signal', async () => {
        const { keep, reach, hatch } = await anEndedOne();
        hatch.state.answers.set(`PATCH ${ENTRIES}/n1`, () => hatchSays(400, 'A note lies within its session.'));
        expect(await keep.changeNote('ws-1', 'n1', { at: minutesAgo(900) })).toEqual({ kind: 'refused', sentence: 'A note lies within its session.' });

        reach.online = false;
        const before = hatch.worked.length;
        expect(await keep.changeNote('ws-1', 'n1', { text: 'x' })).toEqual({ kind: 'needs-signal' });
        unsent(hatch, before);
      });

      it('deletes one, on the 204', async () => {
        const { keep, hatch } = await anEndedOne();

        expect(await keep.deleteNote('ws-1', 'n1')).toEqual({ kind: 'ok' });

        expect(hatch.worked.at(-1)).toMatchObject({ method: 'DELETE', path: `${ENTRIES}/n1` });
        expect(hatch.state.ended!.entries).toEqual([]);
      });

      it('answers the sentence of a refusal to delete one, needs signal, and fails on a 404', async () => {
        const { keep, reach, hatch } = await anEndedOne();
        hatch.state.answers.set(`DELETE ${ENTRIES}/n1`, () => hatchSays(409, 'Not yours.'));
        expect(await keep.deleteNote('ws-1', 'n1')).toEqual({ kind: 'refused', sentence: 'Not yours.' });
        hatch.state.answers.delete(`DELETE ${ENTRIES}/n1`);

        expect(await keep.deleteNote('ws-1', 'gone')).toEqual({ kind: 'failed' });

        reach.online = false;
        expect(await keep.deleteNote('ws-1', 'n1')).toEqual({ kind: 'needs-signal' });
      });

      it('encodes the ids it puts in a path', async () => {
        const { keep, hatch } = await anEndedOne();
        hatch.state.answers.set('DELETE /api/me/work-sessions/a%20b/entries/c%2Fd', () => hatchSays(204));

        expect(await keep.deleteNote('a b', 'c/d')).toEqual({ kind: 'ok' });
        expect(hatch.fetch.mock.calls.at(-1)?.[0]).toBe('/api/me/work-sessions/a%20b/entries/c%2Fd');
      });
    });
  });
});
