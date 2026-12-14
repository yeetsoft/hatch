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
      });
      expect(hatch.callsTo('/api/me/work-sessions/running').length).toBeGreaterThan(0);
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

      expect(await keep.workNotes()).toEqual({ kind: 'ok', notes: [{ id: 'n1', at: Date.parse(minutesAgo(20)), text: 'Kept' }] });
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
});
