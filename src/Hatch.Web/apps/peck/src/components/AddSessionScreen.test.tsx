import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { TimeSession } from '../keep/timeMonth';
import type { AddSessionOutcome, SessionToAdd } from '../keep/workSession';
import { buttonLabelled, findAll, flush } from './testHelpers';

/* There is no DOM here to render into, so `useState` is stood in for: each call keeps a slot, in order. */
let slots: unknown[] = [];
let at = 0;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useId: () => 'f',
  useRef: () => ({ current: null }),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
}));

vi.mock('./StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));

// Noon on a December day: the day the form opens on, and the latest it may be.
const NOW = new Date(2026, 11, 14, 12, 0);
vi.mock('../lib/useNow', () => ({ useNow: () => NOW }));

let search = '';
const goBack = vi.fn();
const replace = vi.fn();
vi.mock('../lib/useRoute', () => ({ go: () => {}, goBack: (path: string) => goBack(path), replace: (path: string) => replace(path), useSearch: () => search }));

let ids = 0;
vi.mock('../keep/uuid', () => ({ newId: () => `id-${++ids}` }));

const addSession = vi.fn<(add: SessionToAdd) => Promise<AddSessionOutcome>>();
vi.mock('../keep', () => ({ keep: { addSession: (add: SessionToAdd) => addSession(add) } }));

// `today` reads the real clock; stand it on the same day as `NOW`.
vi.mock('../lib/reportPeriod', async (original) => ({ ...(await original<typeof import('../lib/reportPeriod')>()), today: () => '2026-12-14' }));

// The shared editor needs a DOM there is none of here: a plain textarea stands in, carrying what the markup
// assertions below read, and `findAll` reaches the real props off the un-rendered `<NoteBox>` element instead.
vi.mock('./NoteBox', () => ({
  NoteBox: ({ id, value, readOnly }: { id: string; value: string; readOnly?: boolean }) => (
    <textarea id={id} value={value} readOnly={readOnly} onChange={() => {}} />
  ),
  noteBoxField: () => null,
}));

const { AddSessionScreen } = await import('./AddSessionScreen');
const { NoteBox } = await import('./NoteBox');
const { AttachControl } = await import('./AttachControl');

const written: TimeSession = { id: 'x', startedAt: 0, endedAt: 1, purpose: null, notes: [], tickets: [], lines: [], seconds: 1, hours: 0, focus: null };

const screen = () => {
  at = 0;
  return AddSessionScreen();
};
const drawn = () => {
  at = 0;
  return renderToStaticMarkup(<AddSessionScreen />);
};
const input = (id: string) => [...findAll(screen(), 'input'), ...findAll(screen(), NoteBox)].find((one) => one.props.id === id)!;
const area = input;
const type = (id: string, value: string) => {
  const found = input(id);
  if (found.type === NoteBox) found.props.onChange(value);
  else found.props.onChange({ target: { value } });
};
const save = async () => {
  await findAll(screen(), 'form')[0].props.onSubmit({ preventDefault() {} });
  await flush();
};
const submit = () => findAll(screen(), 'button').find((one) => one.props.type === 'submit')!;

beforeEach(() => {
  slots = [];
  at = 0;
  ids = 0;
  search = '';
  goBack.mockReset();
  replace.mockReset();
  addSession.mockReset().mockResolvedValue({ kind: 'ok', session: written });
});

describe('<AddSessionScreen>', () => {
  it('labels the day, the start, the end, the hours and the purpose', () => {
    const html = drawn();

    for (const label of ['Day', 'Start', 'End', 'Hours', 'What was it for?']) expect(html).toMatch(new RegExp(`<label for="f-[a-z]+">${label.replace('?', '\\?')}</label>`));
    expect(html).toContain('<h1>Add a session</h1>');
  });

  it('opens on today, and holds the day to today at the latest', () => {
    const html = drawn();

    expect(html).toMatch(/<input[^>]*type="date"[^>]*/);
    expect(html).toContain('value="2026-12-14"');
    expect(html).toContain('max="2026-12-14"');
  });

  it('opens on the day it came from', () => {
    search = '?day=2026-11-05';

    expect(drawn()).toContain('value="2026-11-05"');
  });

  it('opens on today for a day that is none or is ahead', () => {
    search = '?day=2026-12-20';

    expect(drawn()).toContain('value="2026-12-14"');
  });

  it('makes the hours input a decimal pad, and the times time boxes', () => {
    const html = drawn();

    expect(html).toMatch(/inputMode="decimal"/);
    expect(html.match(/type="time"/g)).toHaveLength(2);
  });

  it('works the hours out from the end, and the end out from the hours, whichever was typed last', () => {
    type('f-start', '09:00');
    type('f-end', '10:30');
    expect(input('f-hours').props.value).toBe('1.50');

    type('f-hours', '2');
    expect(input('f-end').props.value).toBe('11:00');
    expect(input('f-hours').props.value).toBe('2');

    type('f-end', '12:15');
    expect(input('f-hours').props.value).toBe('3.25');
  });

  it('shuts Save until a start and an end are known, and then opens it', () => {
    expect(submit().props.disabled).toBe(true);
    type('f-start', '09:00');
    expect(submit().props.disabled).toBe(true);

    type('f-hours', '1.5');

    expect(submit().props.disabled).toBe(false);
  });

  it('has Attach for each note, and shuts Save while any one of them is uploading a file', async () => {
    type('f-start', '09:00');
    type('f-hours', '1.5');
    findAllButton('Add a note').props.onClick();
    findAllButton('Add a note').props.onClick();
    const controls = () => findAll(screen(), AttachControl);
    expect(controls()).toHaveLength(2);
    expect(submit().props.disabled).toBe(false);

    controls()[1].props.onUploading(true);
    expect(submit().props.disabled).toBe(true);
    await save();
    expect(addSession).not.toHaveBeenCalled();

    controls()[0].props.onUploading(true);
    controls()[1].props.onUploading(false);
    expect(submit().props.disabled).toBe(true);

    controls()[0].props.onUploading(false);
    expect(submit().props.disabled).toBe(false);
  });

  it('sends the day, the moments, the purpose and the notes as typed, then returns to the month the session is in', async () => {
    search = '?day=2026-11-05';
    slots = [];
    type('f-start', '09:00');
    type('f-end', '10:30');
    type('f-purpose', '  Wiring the porch ');
    findAllButton('Add a note').props.onClick();
    const [note] = notesOf();
    type(`f-note-${note}`, 'ran the cable');
    type(`f-at-${note}`, '09:45');
    findAllButton('Add a note').props.onClick();
    const second = notesOf()[1];
    type(`f-note-${second}`, 'cleaned up');
    await save();

    expect(addSession).toHaveBeenCalledTimes(1);
    expect(addSession).toHaveBeenCalledWith({
      id: 'id-1',
      startedAt: new Date(2026, 10, 5, 9, 0).toISOString(),
      endedAt: new Date(2026, 10, 5, 10, 30).toISOString(),
      purpose: '  Wiring the porch ',
      notes: [
        { text: 'ran the cable', at: new Date(2026, 10, 5, 9, 45).toISOString() },
        { text: 'cleaned up', at: undefined },
      ],
    });
    expect(replace).toHaveBeenCalledWith('/peck/time?month=2026-11');
  });

  it('leaves a blank note out, and reads a note\'s time after midnight as the next day\'s', async () => {
    type('f-start', '22:00');
    type('f-hours', '3');
    findAllButton('Add a note').props.onClick();
    findAllButton('Add a note').props.onClick();
    const [first] = notesOf();
    type(`f-note-${first}`, 'late');
    type(`f-at-${first}`, '00:30');
    await save();

    expect(addSession.mock.calls[0][0].notes).toEqual([{ text: 'late', at: new Date(2026, 11, 15, 0, 30).toISOString() }]);
  });

  it('wires each note as the shared editor, a three-row box of its own, with no Ctrl+Enter, and leaves picture paste to NoteBox', () => {
    findAllButton('Add a note').props.onClick();
    const [key] = notesOf();
    const box = findAll(screen(), NoteBox)[0];

    expect(box.props).toMatchObject({ id: `f-note-${key}`, rows: 3, ariaLabel: 'Note 1', readOnly: false });
    expect(box.props.onCtrlEnter).toBeUndefined();
    expect(box.props.onPasteImage).toBeUndefined();
    expect(box.props.deferred).toBeUndefined();
  });

  it('removes only the note asked for', () => {
    findAllButton('Add a note').props.onClick();
    findAllButton('Add a note').props.onClick();
    const [first, second] = notesOf();
    type(`f-note-${second}`, 'keep me');

    findAll(screen(), 'button').find((one) => one.props['aria-label'] === 'Remove note 1')!.props.onClick();

    expect(notesOf()).toEqual([second]);
    expect(area(`f-note-${second}`).props.value).toBe('keep me');
    expect(first).not.toBe(second);
  });

  it('shows the sentence of a refusal, and keeps the form as typed', async () => {
    addSession.mockResolvedValue({ kind: 'refused', sentence: 'this would run into the session that started 2026-12-14 09:00 and ended 2026-12-14 11:00' });
    type('f-start', '10:00');
    type('f-hours', '1');
    type('f-purpose', 'Porch');
    await save();

    const html = drawn();
    expect(html).toContain('role="alert"');
    expect(html).toContain('this would run into the session that started 2026-12-14 09:00 and ended 2026-12-14 11:00');
    expect(input('f-start').props.value).toBe('10:00');
    expect(input('f-hours').props.value).toBe('1');
    expect(input('f-purpose').props.value).toBe('Porch');
    expect(replace).not.toHaveBeenCalled();
  });

  it('says it needs signal where there is none, and keeps the form', async () => {
    addSession.mockResolvedValue({ kind: 'needs-signal' });
    type('f-start', '10:00');
    type('f-hours', '1');
    await save();

    expect(drawn()).toContain('Adding a session needs signal.');
    expect(input('f-start').props.value).toBe('10:00');
  });

  it('sends the same id again where nothing changed since the last try, and a new one once something has', async () => {
    addSession.mockResolvedValue({ kind: 'failed' });
    type('f-start', '10:00');
    type('f-hours', '1');
    await save();
    await save();

    expect(addSession.mock.calls.map(([sent]) => sent.id)).toEqual(['id-1', 'id-1']);

    type('f-hours', '2');
    await save();

    expect(addSession.mock.calls[2][0].id).not.toBe('id-1');
  });

  it('clears a refusal once the person types again', async () => {
    addSession.mockResolvedValue({ kind: 'refused', sentence: 'No.' });
    type('f-start', '10:00');
    type('f-hours', '1');
    await save();
    expect(drawn()).toContain('No.');

    type('f-hours', '1.5');

    expect(drawn()).not.toContain('No.');
  });

  it('does not send twice while a save is out', async () => {
    let finish: (outcome: AddSessionOutcome) => void = () => {};
    addSession.mockReturnValue(new Promise((resolve) => (finish = resolve)));
    type('f-start', '10:00');
    type('f-hours', '1');
    const first = save();
    await save();

    expect(addSession).toHaveBeenCalledTimes(1);
    finish({ kind: 'ok', session: written });
    await first;
  });

  it('goes back to the Time page, on the month of the day, from Back and from Cancel', () => {
    search = '?day=2026-11-05';
    slots = [];

    buttonLabelled(screen(), '‹ Back')!.props.onClick();
    buttonLabelled(screen(), 'Cancel')!.props.onClick();

    expect(goBack).toHaveBeenNthCalledWith(1, '/peck/time?month=2026-11');
    expect(goBack).toHaveBeenNthCalledWith(2, '/peck/time?month=2026-11');
    expect(addSession).not.toHaveBeenCalled();
  });
});

function findAllButton(label: string) {
  return buttonLabelled(screen(), label)!;
}

/** The keys of the notes on the form, in order, read off the ids of their text boxes. */
function notesOf(): string[] {
  return findAll(screen(), NoteBox).map((one) => String(one.props.id).replace('f-note-', ''));
}

describe('<AddSessionScreen> the way back to the board', () => {
  it('carries the Hatch mark at 20 right after the Peck mark', () => {
    const html = drawn();
    const peckMark = html.indexOf('class="peck-mark"');

    expect(peckMark).toBeGreaterThanOrEqual(0);
    expect(html.indexOf('href="/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch"')).toBeGreaterThan(peckMark);
    expect(html).toMatch(/class="peck-hatch-entry"[^>]*><svg[^>]*width="20" height="20"/);
  });
});
