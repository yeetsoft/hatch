import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import type { AddNoteOutcome, Note, NotesOutcome } from '../keep/workSession';
import { formatTime } from '../lib/formatTime';
import { buttonLabelled, findAll, flush, type Found } from './testHelpers';
import { isValidElement, type ReactNode } from 'react';

/* There is no DOM here to render into, so React is stood in for, as useWorkSession.test.ts does: each `useState` keeps a
   slot in order, each effect is kept and run by hand, and each `useRef` is a slot a test can put an element in. */
let slots: unknown[] = [];
let refs: { current: unknown }[] = [];
let at = 0;
let refAt = 0;
let effects: (() => void | (() => void))[] = [];

vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
  useRef: () => (refs[refAt] ??= { current: null }, refs[refAt++]),
  useEffect: (run: () => void | (() => void)) => void effects.push(run),
}));

// `renderMarkdown` wraps DOMPurify, which needs a real `window`: stood in for, as DraftCard.test.tsx does.
vi.mock('../lib/renderMarkdown', () => ({
  renderMarkdown: (source: string) => `<p>${source.replace(/<script[^>]*>.*?<\/script>/gi, '')}</p>`,
}));
vi.mock('./StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));
vi.mock('./ClockInButton', () => ({ ClockInButton: () => 'the clock in button' }));
// The shared editor needs a DOM there is none of here: a plain textarea stands in, carrying what the markup
// assertions below read, and `findAll` reaches the real props off the un-rendered `<NoteBox>` element instead.
vi.mock('./NoteBox', () => ({
  NoteBox: ({ id, value, readOnly }: { id: string; value: string; readOnly?: boolean }) => (
    <textarea id={id} value={value} readOnly={readOnly} onChange={() => {}} />
  ),
  noteBoxField: () => null,
}));

const goBack = vi.fn();
vi.mock('../lib/useRoute', () => ({ goBack: (path: string) => goBack(path) }));

const NOW = new Date(2026, 11, 5, 14, 30, 0);
let state: { ready: boolean; session: { id: string; startedAt: string } | null; card: null; now: Date };
vi.mock('../lib/useWorkSession', () => ({ useWorkSession: () => state }));

const workNotes = vi.fn<() => Promise<NotesOutcome>>();
const addNote = vi.fn<(text: string) => Promise<AddNoteOutcome>>();
const noteDraft = vi.fn<() => Promise<string>>();
const setNoteDraft = vi.fn<(text: string) => Promise<void>>();
vi.mock('../keep', () => ({
  keep: {
    workNotes: () => workNotes(),
    addNote: (text: string) => addNote(text),
    noteDraft: () => noteDraft(),
    setNoteDraft: (text: string) => setNoteDraft(text),
  },
}));

const { NoteScreen } = await import('./NoteScreen');
const { NoteRow } = await import('./NoteRow');
const { NoteBox } = await import('./NoteBox');
const { TicketButton } = await import('./TicketButton');
const { AttachControl } = await import('./AttachControl');

/** Every note row in a tree that is not expanded. */
function rowsIn(node: ReactNode): Found[] {
  if (Array.isArray(node)) return node.flatMap(rowsIn);
  if (!isValidElement(node)) return [];
  const found = node as Found;
  return [...(found.type === NoteRow ? [found] : []), ...rowsIn(found.props.children as ReactNode)];
}

/** The Ticket button in a tree that is not expanded. */
function elementOfTicketButton(node: ReactNode): Found | undefined {
  if (Array.isArray(node)) return node.map(elementOfTicketButton).find((one) => one !== undefined);
  if (!isValidElement(node)) return undefined;
  const found = node as Found;
  // Beside Attach, so it is handed to AttachControl as `actions` rather than drawn as its child.
  return found.type === TicketButton ? found : elementOfTicketButton([found.props.actions, found.props.children] as ReactNode);
}

const online = new Set<() => void>();
const at9 = (minutes: number) => new Date(2026, 11, 5, 9, minutes).getTime();
const note = (id: string, when: number, text: string): Note => ({ id, at: when, text });

const render = () => {
  at = 0;
  refAt = 0;
  effects = [];
  return NoteScreen();
};
const html = () => {
  at = 0;
  refAt = 0;
  effects = [];
  return renderToStaticMarkup(<NoteScreen />);
};
const box = (): Found => findAll(render(), NoteBox)[0];
const pressCtrlEnter = () => box().props.onCtrlEnter();

/** Opens the form: render, run what it asks for on opening, and let the answers in. */
async function open() {
  render();
  for (const run of effects) run();
  await flush();
}

beforeEach(() => {
  slots = [];
  refs = [];
  state = { ready: true, session: { id: 'ws-1', startedAt: new Date(2026, 11, 5, 9, 0).toISOString() }, card: null, now: NOW };
  goBack.mockReset();
  workNotes.mockReset().mockResolvedValue({ kind: 'ok', notes: [], lines: [], tickets: [] });
  addNote.mockReset().mockResolvedValue({ kind: 'ok', note: note('n-new', NOW.getTime(), 'saved') });
  noteDraft.mockReset().mockResolvedValue('');
  setNoteDraft.mockReset().mockResolvedValue(undefined);
  online.clear();
  vi.stubGlobal('window', {
    addEventListener: (_: string, listener: () => void) => online.add(listener),
    removeEventListener: (_: string, listener: () => void) => online.delete(listener),
  });
  vi.useFakeTimers({ toFake: ['Date'] });
  vi.setSystemTime(NOW);
});

afterEach(() => {
  vi.useRealTimers();
  vi.unstubAllGlobals();
});

describe('<NoteScreen>', () => {
  it('is a labelled box and Save, disabled while the box is empty', async () => {
    await open();

    const markup = html();

    expect(markup).toContain('<label for="peck-note-box">What did you just do?</label>');
    expect(markup).toMatch(/<textarea[^>]*id="peck-note-box"/);
    expect(markup).toMatch(/<button type="submit" class="peck-button" disabled="">Save<\/button>/);
  });

  it('goes back to where the person was', () => {
    buttonLabelled(render(), '‹ Back')!.props.onClick();

    expect(goBack).toHaveBeenCalledWith('/peck/');
  });

  it('brings back the draft, and focuses the box', async () => {
    noteDraft.mockResolvedValue('Half a thought');
    render();
    const focus = vi.fn();
    refs[0].current = { focus };
    for (const run of effects) run();
    await flush();

    expect(html()).toContain('>Half a thought</textarea>');
    expect(focus).toHaveBeenCalled();
  });

  it('keeps the box shut until the phone has said what the draft is', () => {
    noteDraft.mockReturnValue(new Promise(() => {}));
    render();
    for (const run of effects) run();

    expect(html()).toMatch(/<textarea[^>]*readOnly=""/);
  });

  it('keeps what is typed on the phone, on every change', async () => {
    await open();

    box().props.onChange('Fixed');

    expect(setNoteDraft).toHaveBeenCalledWith('Fixed');
    expect(html()).toContain('>Fixed</textarea>');
    expect(html()).not.toMatch(/<button type="submit" class="peck-button" disabled="">/);
  });

  it('wires the shared editor as a four-row box with Ctrl+Enter, and leaves picture paste to NoteBox', async () => {
    await open();

    const found = box();
    expect(found.props).toMatchObject({ id: 'peck-note-box', rows: 4, ariaLabel: 'What did you just do?' });
    expect(typeof found.props.onCtrlEnter).toBe('function');
    expect(found.props.onPasteImage).toBeUndefined();
    expect(found.props.deferred).toBeUndefined();
  });

  describe('saving', () => {
    async function typed(text: string) {
      await open();
      box().props.onChange(text);
    }

    it('has Attach for the box, and holds Save and Ctrl+Enter while a file is uploading', async () => {
      await typed('Fixed the door');
      const control = () => findAll(render(), AttachControl)[0];
      expect(findAll(control(), NoteBox)).toHaveLength(1);
      expect(html()).not.toMatch(/<button type="submit" class="peck-button" disabled="">/);

      control().props.onUploading(true);
      expect(html()).toMatch(/<button type="submit" class="peck-button" disabled="">Save<\/button>/);
      pressCtrlEnter();
      expect(addNote).not.toHaveBeenCalled();

      control().props.onUploading(false);
      expect(html()).not.toMatch(/<button type="submit" class="peck-button" disabled="">/);
      pressCtrlEnter();
      expect(addNote).toHaveBeenCalledTimes(1);
    });

    it('saves on Ctrl+Enter', async () => {
      await typed('Fixed the door');

      pressCtrlEnter();
      await flush();

      expect(addNote).toHaveBeenCalledWith('Fixed the door');
    });

    it('saves on Save, the form being submitted', async () => {
      await typed('Fixed the door');

      await findAll(render(), 'form')[0].props.onSubmit({ preventDefault() {} });
      await flush();

      expect(addNote).toHaveBeenCalledWith('Fixed the door');
    });

    it('never sends a blank box, by Ctrl+Enter or by Save', async () => {
      await typed('   ');

      pressCtrlEnter();
      await findAll(render(), 'form')[0].props.onSubmit({ preventDefault() {} });
      await flush();

      expect(addNote).not.toHaveBeenCalled();
      expect(html()).toMatch(/<button type="submit" class="peck-button" disabled="">Save<\/button>/);
    });

    it('empties the box and focuses it, and the note joins the list', async () => {
      await typed('saved');
      const focus = vi.fn();
      refs[0].current = { focus };

      pressCtrlEnter();
      await flush();

      const markup = html();
      expect(markup).toContain('></textarea>');
      expect(focus).toHaveBeenCalled();
      expect(markup).toContain('<p>saved</p>');
      expect(markup).toContain(`>${formatTime(NOW.getTime())}</time>`);
    });

    it('reads the notes again once saved, for the tickets the new note names', async () => {
      const door = { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'To Do', landed: false };
      await typed('HA-12');
      workNotes.mockResolvedValue({ kind: 'ok', lines: [], tickets: [door], notes: [note('n-new', NOW.getTime(), 'HA-12')] });

      pressCtrlEnter();
      await flush();

      expect(workNotes).toHaveBeenCalledTimes(2);
      expect(html()).toContain('aria-label="HA-12, Fix the door, Task, To Do"');
      expect(html()).toContain('class="peck-ticket-link"');
    });

    it('keeps the chips where the read after a save fails', async () => {
      const door = { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'To Do', landed: false };
      workNotes.mockResolvedValueOnce({ kind: 'ok', lines: [], tickets: [door], notes: [] });
      await typed('more');
      workNotes.mockResolvedValue({ kind: 'needs-signal' });

      pressCtrlEnter();
      await flush();

      expect(html()).toContain('aria-label="HA-12, Fix the door, Task, To Do"');
    });

    it('has Ticket by the box, which writes into the draft the phone keeps', async () => {
      await typed('Fixed ');
      const button = elementOfTicketButton(render());

      button!.props.onInsert('Fixed HA-12', 11);

      expect(box().props.value).toBe('Fixed HA-12');
      expect(setNoteDraft).toHaveBeenLastCalledWith('Fixed HA-12');
    });

    it('holds the box still while the note is on its way, and takes a second press for nothing', async () => {
      let answer: (outcome: AddNoteOutcome) => void = () => {};
      addNote.mockReturnValue(new Promise((resolve) => (answer = resolve)));
      await typed('Fixed the door');

      pressCtrlEnter();
      expect(html()).toMatch(/<textarea[^>]*readOnly=""/);
      expect(html()).toMatch(/<button type="submit" class="peck-button" disabled="">Save<\/button>/);
      pressCtrlEnter();
      expect(addNote).toHaveBeenCalledTimes(1);

      answer({ kind: 'ok', note: note('n-new', NOW.getTime(), 'Fixed the door') });
      await flush();

      expect(html()).not.toMatch(/<textarea[^>]*readOnly=""/);
    });

    it('says it needs signal, and the text stays in the box', async () => {
      addNote.mockResolvedValue({ kind: 'needs-signal' });
      await typed('Fixed the door');

      pressCtrlEnter();
      await flush();

      const markup = html();
      expect(markup).toContain('Saving a note needs signal.');
      expect(markup).toContain('>Fixed the door</textarea>');
    });

    it('says what Hatch said where it refused, and the text stays', async () => {
      addNote.mockResolvedValue({ kind: 'refused', sentence: 'That session has ended.' });
      await typed('Fixed the door');

      pressCtrlEnter();
      await flush();

      const markup = html();
      expect(markup).toContain('That session has ended.');
      expect(markup).toContain('>Fixed the door</textarea>');
    });

    it('says so where the save throws, and the text stays', async () => {
      addNote.mockRejectedValue(new Error('storage'));
      await typed('Fixed the door');

      pressCtrlEnter();
      await flush();

      expect(html()).toContain('Hatch could not do that. Try again.');
      expect(html()).toContain('>Fixed the door</textarea>');
    });

    it('draws the note once where a read brings it too', async () => {
      addNote.mockResolvedValue({ kind: 'ok', note: note('n1', at9(10), 'Same note') });
      await typed('Same note');
      pressCtrlEnter();
      await flush();

      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(10), 'Same note')], lines: [], tickets: [] });
      for (const run of effects) run();
      online.forEach((listener) => listener());
      await flush();

      expect(html().match(/<p>Same note<\/p>/g)).toHaveLength(1);
    });
  });

  describe('the notes', () => {
    it('are drawn oldest first, each with its time, as markdown', async () => {
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n2', at9(40), 'Second **one**'), note('n1', at9(5), 'First')], lines: [], tickets: [] });
      await open();

      const markup = html();

      expect(markup.indexOf('First')).toBeGreaterThan(-1);
      expect(markup.indexOf('First')).toBeLessThan(markup.indexOf('Second'));
      expect(markup).toContain(`>${formatTime(at9(5))}</time>`);
      expect(markup).toContain(`>${formatTime(at9(40))}</time>`);
      expect(markup).toContain('<div class="peck-markdown peck-note-text"><p>First</p></div>');
    });

    it('have a script stripped by the markdown, not drawn', async () => {
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'Fine<script>alert(1)</script>')], lines: [], tickets: [] });
      await open();

      const markup = html();

      expect(markup).toContain('<p>Fine</p>');
      expect(markup).not.toContain('<script');
    });

    describe('with todo lines', () => {
      const todo = { key: 'ML-3', title: 'Fix the door', listKey: 'ML', listName: 'Home' };
      const made = { id: 'l1', kind: 'todo_made' as const, at: at9(20), todo };

      it('draws a line among the notes in time order, with no way to edit or delete it', async () => {
        workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'First'), note('n2', at9(40), 'Last')], lines: [made], tickets: [] });
        await open();

        const markup = html();

        expect(markup.indexOf('First')).toBeLessThan(markup.indexOf('Fix the door'));
        expect(markup.indexOf('Fix the door')).toBeLessThan(markup.indexOf('Last'));
        expect(markup).toContain('>Made</strong>');
        expect(markup).toContain('href="/peck/lists/ML/todos/ML-3"');
        expect(markup).toContain(`>${formatTime(at9(20))}</time>`);
        // Only the two notes have buttons: Edit and Delete each.
        expect(markup.match(/>Edit</g)).toHaveLength(2);
        expect(markup.match(/>Delete</g)).toHaveLength(2);
      });

      it('does not say there are no notes yet where there are only lines', async () => {
        workNotes.mockResolvedValue({ kind: 'ok', notes: [], lines: [made], tickets: [] });
        await open();

        const markup = html();

        expect(markup).not.toContain('No notes yet.');
        expect(markup).toContain('Fix the door');
      });

      it('replaces the lines on every read, so a todo deleted since leaves no line', async () => {
        workNotes.mockResolvedValue({ kind: 'ok', notes: [], lines: [made], tickets: [] });
        await open();
        expect(html()).toContain('Fix the door');

        workNotes.mockResolvedValue({ kind: 'ok', notes: [], lines: [], tickets: [] });
        for (const run of effects) run();
        online.forEach((listener) => listener());
        await flush();

        expect(html()).not.toContain('Fix the door');
        expect(html()).toContain('No notes yet.');
      });
    });

    it('carry a short date where they were not made today', async () => {
      const earlier = new Date(2026, 10, 30, 16, 5).getTime();
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', earlier, 'Yesterday-ish'), note('n2', at9(5), 'Today')], lines: [], tickets: [] });
      await open();

      const markup = html();

      expect(markup).toContain(`>30 Nov ${formatTime(earlier)}</time>`);
      expect(markup).toContain(`>${formatTime(at9(5))}</time>`);
    });

    it('each have Edit and Delete', async () => {
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'First'), note('n2', at9(40), 'Second')], lines: [], tickets: [] });
      await open();

      const markup = html();

      expect(markup.match(/>Edit</g)).toHaveLength(2);
      expect(markup.match(/>Delete</g)).toHaveLength(2);
    });

    it('are changed in place: a reworded or moved note takes its place by time', async () => {
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'First'), note('n2', at9(40), 'Second')], lines: [], tickets: [] });
      await open();

      rowsIn(render())[0].props.onChanged(note('n1', at9(50), 'First, reworded'));

      const markup = html();
      expect(markup.indexOf('Second')).toBeLessThan(markup.indexOf('First, reworded'));
      expect(markup).not.toContain('<p>First</p>');
      expect(markup.match(/<li class="peck-note"/g)).toHaveLength(2);
    });

    it('are taken out of the list once deleted, and the rest stay', async () => {
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'First'), note('n2', at9(40), 'Second')], lines: [], tickets: [] });
      await open();

      rowsIn(render())[0].props.onRemoved('n1');

      const markup = html();
      expect(markup).not.toContain('<p>First</p>');
      expect(markup).toContain('<p>Second</p>');
    });

    it('are read again after one is deleted, and the tickets come from that read', async () => {
      const door = { key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'To Do', landed: false };
      workNotes.mockResolvedValueOnce({ kind: 'ok', lines: [], tickets: [door], notes: [note('n1', at9(5), 'HA-12'), note('n2', at9(40), 'Second')] });
      await open();
      expect(rowsIn(render())[0].props.tickets).toEqual([door]);
      workNotes.mockResolvedValue({ kind: 'ok', lines: [], tickets: [], notes: [note('n2', at9(40), 'Second')] });

      rowsIn(render())[0].props.onRemoved('n1');
      await flush();

      expect(workNotes).toHaveBeenCalledTimes(2);
      expect(rowsIn(render())[0].props.tickets).toEqual([]);
    });

    it('are read again after one is changed', async () => {
      workNotes.mockResolvedValue({ kind: 'ok', lines: [], tickets: [], notes: [note('n1', at9(5), 'First')] });
      await open();

      rowsIn(render())[0].props.onChanged(note('n1', at9(5), 'First, HA-12'));
      await flush();

      expect(workNotes).toHaveBeenCalledTimes(2);
    });

    it('are bounded by the running session\'s start, to now', async () => {
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'First')], lines: [], tickets: [] });
      await open();

      const row = rowsIn(render())[0];

      expect(row.props).toMatchObject({ session: 'ws-1', bounds: { start: new Date(2026, 11, 5, 9, 0).getTime(), end: null } });
    });

    it('say there are none yet', async () => {
      await open();

      expect(html()).toContain('No notes yet.');
    });

    it('say they need signal to show, with the box still there to write in', async () => {
      workNotes.mockResolvedValue({ kind: 'needs-signal' });
      await open();

      const markup = html();

      expect(markup).toContain('Notes need signal to show.');
      expect(markup).toContain('<textarea');
    });

    it('are read again when signal returns', async () => {
      workNotes.mockResolvedValueOnce({ kind: 'needs-signal' });
      await open();
      expect(html()).toContain('Notes need signal to show.');
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'Back')], lines: [], tickets: [] });

      online.forEach((listener) => listener());
      await flush();

      const markup = html();
      expect(markup).toContain('<p>Back</p>');
      expect(markup).not.toContain('Notes need signal to show.');
    });

    it('offer another try where Hatch could not be read', async () => {
      workNotes.mockResolvedValueOnce({ kind: 'failed' });
      await open();
      expect(html()).toContain('Hatch could not read the notes.');
      workNotes.mockResolvedValue({ kind: 'ok', notes: [note('n1', at9(5), 'There')], lines: [], tickets: [] });

      buttonLabelled(render(), 'Try again')!.props.onClick();
      await flush();

      expect(html()).toContain('<p>There</p>');
    });

    it('stop listening for signal when the form closes', async () => {
      render();
      const closers = effects.map((run) => run());
      await flush();
      expect(online.size).toBe(1);

      closers.forEach((close) => typeof close === 'function' && close());

      expect(online.size).toBe(0);
    });
  });

  describe('with no session running', () => {
    it('says so and offers Clock in, with no box', () => {
      state = { ...state, session: null };

      const markup = html();

      expect(markup).toContain('You are not clocked in');
      expect(markup).toContain('the clock in button');
      expect(markup).not.toContain('<textarea');
      expect(workNotes).not.toHaveBeenCalled();
    });

    it('asks Hatch for nothing before the phone has said which session runs', async () => {
      state = { ...state, ready: false, session: null };

      await open();

      expect(html()).not.toContain('You are not clocked in');
      expect(workNotes).not.toHaveBeenCalled();
      expect(noteDraft).not.toHaveBeenCalled();
    });
  });
});

describe('<NoteScreen> the way back to the board', () => {
  it('carries the Hatch mark at 20 right after the Peck mark', () => {
    const markup = html();
    const peckMark = markup.indexOf('class="peck-mark"');

    expect(peckMark).toBeGreaterThanOrEqual(0);
    expect(markup.indexOf('href="/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch"')).toBeGreaterThan(peckMark);
    expect(markup).toMatch(/class="peck-hatch-entry"[^>]*><svg[^>]*width="20" height="20"/);
  });
});
