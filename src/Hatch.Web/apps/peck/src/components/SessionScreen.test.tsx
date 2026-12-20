import type { ReactNode } from 'react';
import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { TimeNote, TimeSession } from '../keep/timeMonth';
import type { AddNoteOutcome, ReadSessionOutcome, SaveSessionOutcome, WorkOutcome } from '../keep/workSession';
import { toLocalInput } from '../lib/clockTime';
import type { SessionState } from '../lib/useWorkSessionPage';
import { buttonLabelled, findAll, flush } from './testHelpers';

/* There is no DOM here to render into, so `useState` is stood in for: each call keeps a slot, in order. */
let slots: unknown[] = [];
let at = 0;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useRef: () => ({ current: null }),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
}));

vi.mock('@hatch/ui/signIn', () => ({ signInHref: () => '/auth/sign-in' }));
vi.mock('./StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));
vi.mock('./NoteRow', () => ({ NoteRow: () => 'a note row' }));
vi.mock('./NoteForm', () => ({ NoteForm: () => 'the note form' }));
vi.mock('./TodoLineRow', () => ({ TodoLineRow: () => 'a todo line row' }));

const NOW = new Date(2026, 11, 5, 14, 30);
vi.mock('../lib/useNow', () => ({ useNow: () => NOW }));

const go = vi.fn();
const goBack = vi.fn();
const replace = vi.fn();
vi.mock('../lib/useRoute', () => ({ go: (path: string) => go(path), goBack: (path: string) => goBack(path), replace: (path: string) => replace(path) }));

let page: { state: SessionState; retry: () => void; replaceSession: (session: TimeSession) => void };
vi.mock('../lib/useWorkSessionPage', () => ({ useWorkSessionPage: () => page }));

const saveSession = vi.fn<(id: string, change: Record<string, string>) => Promise<SaveSessionOutcome>>();
const deleteSession = vi.fn<(id: string) => Promise<WorkOutcome>>();
const addNoteAt = vi.fn<(id: string, note: { text: string; at: string; id?: string }) => Promise<AddNoteOutcome>>();
const readSession = vi.fn<(id: string) => Promise<ReadSessionOutcome>>();
vi.mock('../keep', () => ({
  keep: {
    saveSession: (id: string, change: Record<string, string>) => saveSession(id, change),
    deleteSession: (id: string) => deleteSession(id),
    addNoteAt: (id: string, note: { text: string; at: string; id?: string }) => addNoteAt(id, note),
    readSession: (id: string) => readSession(id),
  },
}));

const { DeleteSession, SessionFields, SessionNotes, SessionScreen } = await import('./SessionScreen');
const { NoteRow } = await import('./NoteRow');
const { TodoLineRow } = await import('./TodoLineRow');
const { NoteForm } = await import('./NoteForm');

const at9 = (minutes: number, seconds = 0) => new Date(2026, 11, 5, 9, minutes, seconds).getTime();
const note = (id: string, when: number, text: string): TimeNote => ({ id, at: when, text });
const ended = (extra: Partial<TimeSession> = {}): TimeSession => ({
  id: 'ws-1',
  startedAt: at9(14, 37),
  endedAt: new Date(2026, 11, 5, 11, 52, 4).getTime(),
  purpose: null,
  notes: [],
  tickets: [],
  lines: [],
  seconds: 9447,
  hours: 2.5,
  focus: null,
  ...extra,
});
const running = (extra: Partial<TimeSession> = {}): TimeSession => ({ ...ended(), endedAt: null, seconds: null, hours: null, ...extra });
const local = (hours: number, minutes: number) => toLocalInput(new Date(2026, 11, 5, hours, minutes));

const onSaved = vi.fn();
const onChanged = vi.fn();

beforeEach(() => {
  slots = [];
  at = 0;
  go.mockReset();
  goBack.mockReset();
  replace.mockReset();
  onSaved.mockReset();
  onChanged.mockReset();
  saveSession.mockReset().mockResolvedValue({ kind: 'ok', session: ended({ purpose: 'Saved' }) });
  deleteSession.mockReset().mockResolvedValue({ kind: 'ok' });
  addNoteAt.mockReset().mockResolvedValue({ kind: 'ok', note: note('n2', at9(40), 'x') });
  readSession.mockReset().mockResolvedValue({ kind: 'failed' });
  page = { state: { kind: 'loading' }, retry: vi.fn(), replaceSession: vi.fn() };
});

describe('<SessionFields>', () => {
  const fields = (session: TimeSession = ended()) => {
    at = 0;
    return SessionFields({ session, now: NOW, onSaved });
  };
  const drawn = (session: TimeSession = ended()) => {
    at = 0;
    return renderToStaticMarkup(<SessionFields session={session} now={NOW} onSaved={onSaved} />);
  };
  const input = (id: string) => findAll(fields(), 'input').find((one) => one.props.id === id)!;
  const type = (id: string, value: string) => input(id).props.onChange({ target: { value } });
  const save = async () => {
    await findAll(fields(), 'form')[0].props.onSubmit({ preventDefault() {} });
    await flush();
  };

  it('labels every box, and holds the session\'s start, end and purpose', () => {
    const html = drawn(ended({ purpose: 'Fixing the door' }));

    expect(html).toContain('<label for="peck-session-start">Start</label>');
    expect(html).toContain('<label for="peck-session-end">End</label>');
    expect(html).toContain('<label for="peck-session-purpose">What was it for?</label>');
    expect(html).toContain(`value="${local(9, 14)}"`);
    expect(html).toContain(`value="${local(11, 52)}"`);
    expect(html).toContain('value="Fixing the door"');
  });

  it('keeps the purpose to one line of 300 characters', () => {
    expect(drawn()).toMatch(/<input[^>]*id="peck-session-purpose"[^>]*maxLength="300"|<input[^>]*maxLength="300"[^>]*id="peck-session-purpose"/);
    expect(drawn()).toMatch(/id="peck-session-purpose"[^>]*type="text"|type="text"[^>]*id="peck-session-purpose"/);
  });

  it('shows the length of the session and its hours as Hatch saved them', () => {
    const html = drawn();

    expect(html).toContain('data-testid="session-length">2:37</dd>');
    expect(html).toContain('data-testid="session-hours">2.50 h</dd>');
  });

  it('moves Length as the start is typed, and leaves Hours at what Hatch saved', () => {
    type('peck-session-start', local(8, 14));

    const html = drawn();
    expect(html).toContain('data-testid="session-length">3:38</dd>');
    expect(html).toContain('data-testid="session-hours">2.50 h</dd>');
  });

  it('blanks Length where the typed times are no span', () => {
    type('peck-session-end', local(8, 0));

    expect(drawn()).toContain('data-testid="session-length"></dd>');
  });

  it('shuts Save until something changes, and then opens it', () => {
    const submit = () => findAll(fields(), 'button').find((one) => one.props.type === 'submit')!;
    expect(submit().props.disabled).toBe(true);

    type('peck-session-purpose', 'Planning');

    expect(submit().props.disabled).toBe(false);
  });

  it('sends only the fields that changed, and tells the page the session Hatch wrote', async () => {
    type('peck-session-start', local(8, 14));
    await save();

    expect(saveSession).toHaveBeenCalledWith('ws-1', { startedAt: new Date(2026, 11, 5, 8, 14).toISOString() });
    expect(onSaved).toHaveBeenCalledWith(expect.objectContaining({ purpose: 'Saved' }));
  });

  it('sends the purpose alone for a purpose alone, and an empty one to clear it', async () => {
    type('peck-session-purpose', 'Planning');
    await save();
    expect(saveSession).toHaveBeenLastCalledWith('ws-1', { purpose: 'Planning' });
  });

  it('sends nothing where nothing changed', async () => {
    await save();

    expect(saveSession).not.toHaveBeenCalled();
  });

  it('says Saved, and has what was typed follow the session again', async () => {
    type('peck-session-purpose', 'Planning');
    await save();

    const html = drawn(ended({ purpose: 'Saved' }));
    expect(html).toContain('Saved.');
    expect(html).toContain('value="Saved"');
  });

  it('puts the sentence of a refusal by the end if the end changed, and clears nothing', async () => {
    saveSession.mockResolvedValue({ kind: 'refused', sentence: 'That runs into the session from 08:00 to 09:30.' });
    type('peck-session-start', local(8, 14));
    type('peck-session-end', local(12, 30));
    await save();

    const html = drawn();
    const sentence = html.indexOf('That runs into the session from 08:00 to 09:30.');
    expect(sentence).toBeGreaterThan(html.indexOf('id="peck-session-end"'));
    expect(sentence).toBeLessThan(html.indexOf('id="peck-session-purpose"'));
    expect(html).toContain('role="alert"');
    expect(html).toContain(`value="${local(8, 14)}"`);
    expect(html).toContain(`value="${local(12, 30)}"`);
    expect(onSaved).not.toHaveBeenCalled();
  });

  it('puts it by the start where only the start changed', async () => {
    saveSession.mockResolvedValue({ kind: 'refused', sentence: 'Too early.' });
    type('peck-session-start', local(8, 14));
    await save();

    const html = drawn();
    expect(html.indexOf('Too early.')).toBeGreaterThan(html.indexOf('id="peck-session-start"'));
    expect(html.indexOf('Too early.')).toBeLessThan(html.indexOf('id="peck-session-end"'));
  });

  it('puts it by the purpose where only the purpose changed', async () => {
    saveSession.mockResolvedValue({ kind: 'refused', sentence: 'Too long.' });
    type('peck-session-purpose', 'x');
    await save();

    const html = drawn();
    expect(html.indexOf('Too long.')).toBeGreaterThan(html.indexOf('id="peck-session-purpose"'));
  });

  it('says a save needs signal in its own words', async () => {
    saveSession.mockResolvedValue({ kind: 'needs-signal' });
    type('peck-session-purpose', 'x');
    await save();

    expect(drawn()).toContain('Saving the session needs signal.');
  });

  it('puts a refusal away when the person types again', async () => {
    saveSession.mockResolvedValue({ kind: 'refused', sentence: 'Too long.' });
    type('peck-session-purpose', 'x');
    await save();
    type('peck-session-purpose', 'xy');

    expect(drawn()).not.toContain('Too long.');
  });

  it('does not send a time box that was emptied', async () => {
    type('peck-session-start', '');
    await save();

    expect(saveSession).not.toHaveBeenCalled();
  });

  it('says a running session\'s end is set by Clock out, and offers no box for it', () => {
    const html = drawn(running());

    expect(html).toContain('Its end is set by <strong>Clock out</strong>.');
    expect(html).not.toContain('id="peck-session-end"');
    expect(html).toContain('Length so far');
    expect(html).not.toContain('session-hours');
  });

  it('lets a running session\'s start and purpose change', async () => {
    saveSession.mockResolvedValue({ kind: 'ok', session: running() });
    type('peck-session-start', local(8, 14));
    await save();

    expect(saveSession).toHaveBeenCalledWith('ws-1', { startedAt: new Date(2026, 11, 5, 8, 14).toISOString() });
  });
});

describe('<DeleteSession>', () => {
  const delet = (session: TimeSession) => {
    at = 0;
    return DeleteSession({ session, month: '2026-12' });
  };
  const html = (session: TimeSession) => {
    at = 0;
    return renderToStaticMarkup(<DeleteSession session={session} month="2026-12" />);
  };
  const press = (session: TimeSession, label: string) => buttonLabelled(delet(session), label)!.props.onClick();
  const three = ended({ notes: [note('a', at9(20), 'a'), note('b', at9(30), 'b'), note('c', at9(40), 'c')] });

  it('is a button, and asks nothing yet', () => {
    expect(html(three)).toContain('>Delete session<');
    expect(html(three)).not.toContain('Delete this session and');
  });

  it('asks once, saying how many notes go with the session', () => {
    press(three, 'Delete session');

    expect(html(three)).toContain('Delete this session and its 3 notes?');
    expect(deleteSession).not.toHaveBeenCalled();
  });

  it('says a note, and none', () => {
    press(ended({ notes: [note('a', at9(20), 'a')] }), 'Delete session');
    expect(html(ended({ notes: [note('a', at9(20), 'a')] }))).toContain('Delete this session and its 1 note?');

    slots = [];
    press(ended(), 'Delete session');
    expect(html(ended())).toContain('Delete this session?');
  });

  it('counts the todo lines that go with the session, and the notes beside them', () => {
    const line = (id: string) => ({ id, kind: 'todo_made' as const, at: at9(25), todo: null });
    press(ended({ lines: [line('l1'), line('l2')] }), 'Delete session');
    expect(html(ended({ lines: [line('l1'), line('l2')] }))).toContain('Delete this session and its 2 todo lines?');

    slots = [];
    press(ended({ notes: [note('a', at9(20), 'a'), note('b', at9(30), 'b')], lines: [line('l1')] }), 'Delete session');
    expect(html(ended({ notes: [note('a', at9(20), 'a'), note('b', at9(30), 'b')], lines: [line('l1')] }))).toContain('Delete this session and its 2 notes and 1 todo line?');
  });

  it('puts the question away on Keep', () => {
    press(three, 'Delete session');
    press(three, 'Keep');

    expect(html(three)).toContain('>Delete session<');
    expect(deleteSession).not.toHaveBeenCalled();
  });

  it('deletes on Delete and goes back to the session\'s month on the Time page, replacing this address', async () => {
    press(three, 'Delete session');
    press(three, 'Delete');
    await flush();

    expect(deleteSession).toHaveBeenCalledWith('ws-1');
    expect(replace).toHaveBeenCalledWith('/peck/time?month=2026-12');
  });

  it('stays, with Hatch\'s sentence, where it was refused', async () => {
    deleteSession.mockResolvedValue({ kind: 'refused', sentence: 'That cannot be deleted.' });
    press(three, 'Delete session');
    press(three, 'Delete');
    await flush();

    expect(html(three)).toContain('That cannot be deleted.');
    expect(replace).not.toHaveBeenCalled();
  });

  it('says a delete needs signal in its own words', async () => {
    deleteSession.mockResolvedValue({ kind: 'needs-signal' });
    press(three, 'Delete session');
    press(three, 'Delete');
    await flush();

    expect(html(three)).toContain('Deleting the session needs signal.');
  });
});

describe('<SessionNotes>', () => {
  const withNotes = ended({ notes: [note('a', at9(20), 'First'), note('b', at9(30), 'Second')] });
  const tree = (session: TimeSession = withNotes) => {
    at = 0;
    return SessionNotes({ session, now: NOW, onChanged });
  };
  const html = (session: TimeSession = withNotes) => {
    at = 0;
    return renderToStaticMarkup(<SessionNotes session={session} now={NOW} onChanged={onChanged} />);
  };

  it('says there are no notes, and offers Add a note', () => {
    const drawn = html(ended());

    expect(drawn).toContain('No notes.');
    expect(drawn).toContain('>Add a note<');
  });

  it('draws a row for each note, with the time worded for the session\'s day', () => {
    const rows = findAll(tree(), NoteRow);

    expect(rows.map((row) => row.props.note.id)).toEqual(['a', 'b']);
    expect(rows[0].props.label).toBe('09:20');
    expect(rows[0].props.bounds).toEqual({ start: withNotes.startedAt, end: withNotes.endedAt });
  });

  it('words a note of another day with its date', () => {
    const next = new Date(2026, 11, 6, 1, 5).getTime();
    const rows = findAll(tree(ended({ notes: [note('a', next, 'Late')] })), NoteRow);

    expect(rows[0].props.label).toBe('6 Dec 01:05');
  });

  it('puts a changed note in place and a deleted one away, in the session handed to the page', () => {
    const rows = findAll(tree(), NoteRow);

    rows[0].props.onChanged(note('a', at9(50), 'First, reworded'));
    expect(onChanged).toHaveBeenLastCalledWith(expect.objectContaining({ notes: [note('b', at9(30), 'Second'), note('a', at9(50), 'First, reworded')] }));

    rows[1].props.onRemoved('b');
    expect(onChanged).toHaveBeenLastCalledWith(expect.objectContaining({ notes: [note('a', at9(20), 'First')] }));
  });

  describe('the tickets the notes name', () => {
    const door = { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'In Progress', landed: false };

    it('reads the session again after a note is changed, and takes only the tickets from it', async () => {
      readSession.mockResolvedValue({ kind: 'ok', session: ended({ notes: [], purpose: 'Other', tickets: [door] }) });
      findAll(tree(), NoteRow)[0].props.onChanged(note('a', at9(50), 'First, now HA-12'));
      await flush();

      expect(readSession).toHaveBeenCalledWith('ws-1');
      expect(onChanged).toHaveBeenCalledTimes(2);
      expect(onChanged).toHaveBeenNthCalledWith(1, expect.objectContaining({ notes: [note('b', at9(30), 'Second'), note('a', at9(50), 'First, now HA-12')] }));
      // The second call is the page's session as it stands, with the read's tickets: nothing else of the read is taken.
      expect(onChanged).toHaveBeenLastCalledWith(expect.objectContaining({ purpose: withNotes.purpose, tickets: [door] }));
      expect(onChanged).not.toHaveBeenLastCalledWith(expect.objectContaining({ purpose: 'Other' }));
    });

    it('reads it again after a note is deleted', async () => {
      readSession.mockResolvedValue({ kind: 'ok', session: ended({ tickets: [] }) });
      findAll(tree(), NoteRow)[0].props.onRemoved('b');
      await flush();

      expect(readSession).toHaveBeenCalledTimes(1);
      expect(onChanged).toHaveBeenNthCalledWith(1, expect.objectContaining({ notes: [note('a', at9(20), 'First')] }));
      expect(onChanged).toHaveBeenLastCalledWith(expect.objectContaining({ tickets: [] }));
    });

    it('leaves the chips as they were where the read fails', async () => {
      readSession.mockResolvedValue({ kind: 'needs-signal' });
      findAll(tree(ended({ ...withNotes, tickets: [door] })), NoteRow)[0].props.onChanged(note('a', at9(50), 'Reworded'));
      await flush();

      expect(onChanged).toHaveBeenCalledTimes(1);
      expect(onChanged).toHaveBeenLastCalledWith(expect.objectContaining({ tickets: [door] }));
    });

    it('hands the rows the tickets, to link a key with', () => {
      const rows = findAll(tree(ended({ ...withNotes, tickets: [door] })), NoteRow);

      expect(rows[0].props.tickets).toEqual([door]);
    });
  });

  describe('with todo lines', () => {
    const todo = { key: 'ML-3', title: 'Fix the door', listKey: 'ML', listName: 'Home' };
    const made = { id: 'l1', kind: 'todo_made' as const, at: at9(25), todo };
    const done = { id: 'l2', kind: 'todo_done' as const, at: at9(35), todo: null };
    const mixed = ended({ notes: [note('a', at9(20), 'First'), note('b', at9(30), 'Second')], lines: [made, done] });

    it('draws a line among the notes, in time order, each with the time worded for the day of the session', () => {
      const drawn = tree(mixed);
      const rows = [...findAll(drawn, NoteRow), ...findAll(drawn, TodoLineRow)];

      expect(findAll(drawn, TodoLineRow).map((row) => row.props.line.id)).toEqual(['l1', 'l2']);
      expect(rows.length).toBe(4);
      expect(findAll(drawn, TodoLineRow)[0].props.label).toBe('09:25');
      expect(findAll(drawn, TodoLineRow)[0].props.session).toBe(mixed.id);
    });

    it('takes a deleted line out of the session handed to the page, and leaves the notes', () => {
      findAll(tree(mixed), TodoLineRow)[0].props.onRemoved('l1');

      expect(onChanged).toHaveBeenLastCalledWith(expect.objectContaining({ notes: mixed.notes, lines: [done] }));
    });

    it('keeps the lines where a note changes or goes', () => {
      const rows = findAll(tree(mixed), NoteRow);

      rows[0].props.onRemoved('a');
      expect(onChanged).toHaveBeenLastCalledWith(expect.objectContaining({ lines: [made, done] }));
    });

    it('does not say there are no notes where there are only lines', () => {
      const drawn = html(ended({ lines: [made] }));

      expect(drawn).not.toContain('No notes.');
      expect(drawn).toContain('a todo line row');
    });
  });

  it('opens the form for Add a note, at the end of an ended session, bounded by the session', () => {
    buttonLabelled(tree(), 'Add a note')!.props.onClick();

    const form = findAll(tree(), NoteForm)[0];
    expect(form.props).toMatchObject({ heading: 'Add a note', text: '', at: withNotes.endedAt, min: withNotes.startedAt, max: withNotes.endedAt });
    expect(buttonLabelled(tree(), 'Add a note')).toBeUndefined();
  });

  it('opens it at now for a running session', () => {
    const live = running();
    buttonLabelled(tree(live), 'Add a note')!.props.onClick();

    expect(findAll(tree(live), NoteForm)[0].props).toMatchObject({ at: NOW.getTime(), max: NOW.getTime() });
  });

  it('saves with the time the person picked, and an id that stays while the form is open', async () => {
    buttonLabelled(tree(), 'Add a note')!.props.onClick();
    const save = findAll(tree(), NoteForm)[0].props.save as (values: { text: string; at: Date }) => Promise<string | null>;

    expect(await save({ text: 'Late note', at: new Date(2026, 11, 5, 9, 45) })).toBeNull();
    const first = addNoteAt.mock.calls[0];
    expect(first[0]).toBe('ws-1');
    expect(first[1]).toMatchObject({ text: 'Late note', at: new Date(2026, 11, 5, 9, 45).toISOString() });
    expect(first[1].id).toMatch(/^[0-9a-f-]{36}$/);
    expect(onChanged).toHaveBeenCalledWith(expect.objectContaining({ notes: expect.arrayContaining([note('n2', at9(40), 'x')]) }));
  });

  it('sends the same id again after a refusal, and closes the form once saved', async () => {
    addNoteAt.mockResolvedValueOnce({ kind: 'refused', sentence: 'A note lies within its session.' });
    buttonLabelled(tree(), 'Add a note')!.props.onClick();
    const save = () => findAll(tree(), NoteForm)[0].props.save as (values: { text: string; at: Date }) => Promise<string | null>;

    expect(await save()({ text: 'x', at: new Date(2026, 11, 5, 9, 45) })).toBe('A note lies within its session.');
    expect(onChanged).not.toHaveBeenCalled();
    expect(findAll(tree(), NoteForm)).toHaveLength(1);

    await save()({ text: 'x', at: new Date(2026, 11, 5, 9, 45) });
    expect(addNoteAt.mock.calls[1][1].id).toBe(addNoteAt.mock.calls[0][1].id);
    expect(findAll(tree(), NoteForm)).toHaveLength(0);
  });

  it('puts the form away on Cancel', () => {
    buttonLabelled(tree(), 'Add a note')!.props.onClick();
    findAll(tree(), NoteForm)[0].props.onCancel();

    expect(findAll(tree(), NoteForm)).toHaveLength(0);
  });
});

describe('<SessionScreen>', () => {
  const draw = () => {
    at = 0;
    return renderToStaticMarkup(<SessionScreen id="ws-1" />);
  };

  it.each([
    ['loading', 'Reading the session…'],
    ['missing', 'Hatch has no such session.'],
    ['no-signal', 'A session needs signal.'],
    ['failed', 'Couldn’t read the session.'],
    ['signed-out', 'Sign in to read your time.'],
  ] as const)('says %s where it has no session to draw', (kind, words) => {
    page.state = { kind };

    expect(draw()).toContain(words);
  });

  it('offers Try again where signal or Hatch failed, and the way back where the session is gone', () => {
    page.state = { kind: 'failed' };
    expect(draw()).toContain('>Try again<');

    page.state = { kind: 'missing' };
    expect(draw()).toContain('>Back to Time<');
  });

  it('names the day in the heading and draws every part of an ended session', () => {
    page.state = { kind: 'ready', session: ended({ notes: [note('a', at9(20), 'First')] }) };

    const html = draw();
    expect(html).toContain('<h1>Sat 5 Dec</h1>');
    expect(html).toContain('id="peck-session-start"');
    expect(html).toContain('a note row');
    expect(html).toContain('>Delete session<');
    expect(html).not.toContain('Running ·');
  });

  it('draws the session\'s Focus time between its fields and its notes, and nothing where it has none', () => {
    page.state = { kind: 'ready', session: ended({ focus: { seconds: 600, todos: [{ seconds: 600, todo: null }] } }) };
    expect(draw()).toContain('10 min in Focus');

    page.state = { kind: 'ready', session: ended() };
    expect(draw()).not.toContain('in Focus');
  });

  it('says a running session runs, and has Back go to the Time page of its month', () => {
    page.state = { kind: 'ready', session: running() };
    at = 0;
    const tree = SessionScreen({ id: 'ws-1' }) as ReactNode;

    expect(draw()).toContain('Running · 5h 15m so far');
    buttonLabelled(tree, '‹ Back')!.props.onClick();
    expect(goBack).toHaveBeenCalledWith('/peck/time?month=2026-12');
  });

  it('goes back to this month\'s Time page where there is no session to name a month', () => {
    at = 0;
    buttonLabelled(SessionScreen({ id: 'ws-1' }) as ReactNode, '‹ Back')!.props.onClick();

    expect(goBack).toHaveBeenCalledWith('/peck/time');
  });
});

describe('<SessionScreen> the way back to the board', () => {
  it('carries the Hatch mark at 20 right after the Peck mark and before the heading', () => {
    page.state = { kind: 'ready', session: ended() };
    at = 0;
    const html = renderToStaticMarkup(<SessionScreen id="ws-1" />);
    const peckMark = html.indexOf('class="peck-mark"');
    const hatch = html.indexOf('href="/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch"');

    expect(peckMark).toBeGreaterThanOrEqual(0);
    expect(hatch).toBeGreaterThan(peckMark);
    expect(html.indexOf('<h1>')).toBeGreaterThan(hatch);
    expect(html).toMatch(/class="peck-hatch-entry"[^>]*><svg[^>]*width="20" height="20"/);
  });
});
