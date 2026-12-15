import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { TimeNote } from '../keep/timeMonth';
import type { AddNoteOutcome, WorkOutcome } from '../keep/workSession';
import { buttonLabelled, flush, type Found } from './testHelpers';

/* There is no DOM here to render into, so `useState` is stood in for: each call keeps a slot, in order. */
let slots: unknown[] = [];
let at = 0;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useMemo: (make: () => unknown) => make(),
  useRef: () => ({ current: null }),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
}));
vi.mock('../lib/renderMarkdown', () => ({ renderMarkdown: (source: string) => `<p>${source}</p>` }));

const changeNote = vi.fn<(session: string, note: string, change: { text?: string; at?: string }) => Promise<AddNoteOutcome>>();
const deleteNote = vi.fn<(session: string, note: string) => Promise<WorkOutcome>>();
vi.mock('../keep', () => ({
  keep: { changeNote: (...sent: [string, string, { text?: string; at?: string }]) => changeNote(...sent), deleteNote: (...sent: [string, string]) => deleteNote(...sent) },
}));
vi.mock('./NoteForm', () => ({ NoteForm: () => 'the note form' }));

const { NoteRow } = await import('./NoteRow');

const NOW = new Date(2026, 11, 5, 14, 30);
const NOTE: TimeNote = { id: 'n1', at: new Date(2026, 11, 5, 9, 30, 41).getTime(), text: 'Fixed the door' };
const onChanged = vi.fn();
const onRemoved = vi.fn();

const row = (note: TimeNote = NOTE) => {
  at = 0;
  return NoteRow({ session: 'ws-1', note, label: '09:30', bounds: { start: new Date(2026, 11, 5, 9, 0).getTime(), end: null }, now: NOW, onChanged, onRemoved });
};
const html = () => {
  at = 0;
  return renderToStaticMarkup(<NoteRow session="ws-1" note={NOTE} label="09:30" bounds={{ start: 0, end: null }} now={NOW} onChanged={onChanged} onRemoved={onRemoved} />);
};
const press = (label: string) => buttonLabelled(row(), label)!.props.onClick();

beforeEach(() => {
  slots = [];
  changeNote.mockReset().mockResolvedValue({ kind: 'ok', note: { ...NOTE, text: 'Reworded' } });
  deleteNote.mockReset().mockResolvedValue({ kind: 'ok' });
  onChanged.mockReset();
  onRemoved.mockReset();
});

describe('<NoteRow>', () => {
  it('shows the note\'s time and text, with Edit and Delete', () => {
    const drawn = html();

    expect(drawn).toContain('>09:30</time>');
    expect(drawn).toContain('<p>Fixed the door</p>');
    expect(drawn).toContain('>Edit<');
    expect(drawn).toContain('>Delete<');
  });

  it('links a key that names a ticket of the session, whatever case it was typed in, and no other', () => {
    const drawn = renderToStaticMarkup(
      <NoteRow
        session="ws-1"
        note={{ ...NOTE, text: 'Fixed ha-12, not HA-99' }}
        label="09:30"
        bounds={{ start: 0, end: null }}
        now={NOW}
        tickets={[{ key: 'HA-12', title: 'Fix the door', type: 'Task', column: 'To Do', landed: false }]}
        onChanged={onChanged}
        onRemoved={onRemoved}
      />,
    );

    expect(drawn).toContain('<p>Fixed <a class="peck-ticket-link" href="/issues/HA-12" target="_blank" rel="noopener noreferrer">ha-12</a>, not HA-99</p>');
  });

  it('opens the note\'s text and time for Edit, and shows nothing else of the note', () => {
    press('Edit');

    const drawn = html();
    expect(drawn).toContain('the note form');
    expect(drawn).not.toContain('>Edit<');
  });

  it('asks once before Delete, and sends nothing yet', () => {
    press('Delete');

    expect(html()).toContain('Delete this note?');
    expect(deleteNote).not.toHaveBeenCalled();
    expect(buttonLabelled(row(), 'Keep')).toBeDefined();
  });

  it('puts the question away on Keep, and the note stays', () => {
    press('Delete');
    press('Keep');

    expect(html()).not.toContain('Delete this note?');
    expect(onRemoved).not.toHaveBeenCalled();
  });

  it('deletes on the second Delete, and tells the page', async () => {
    press('Delete');
    press('Delete');
    await flush();

    expect(deleteNote).toHaveBeenCalledWith('ws-1', 'n1');
    expect(onRemoved).toHaveBeenCalledWith('n1');
  });

  it('shows the sentence of a refusal to delete, and keeps the note', async () => {
    deleteNote.mockResolvedValue({ kind: 'refused', sentence: 'Not yours.' });
    press('Delete');
    press('Delete');
    await flush();

    expect(html()).toContain('Not yours.');
    expect(onRemoved).not.toHaveBeenCalled();
  });

  it('says a delete needs signal in its own words', async () => {
    deleteNote.mockResolvedValue({ kind: 'needs-signal' });
    press('Delete');
    press('Delete');
    await flush();

    expect(html()).toContain('Deleting a note needs signal.');
  });

  it('says so where the delete itself threw', async () => {
    deleteNote.mockRejectedValue(new Error('boom'));
    press('Delete');
    press('Delete');
    await flush();

    expect(html()).toContain('Hatch could not do that. Try again.');
    expect(onRemoved).not.toHaveBeenCalled();
  });
});

describe('<NoteRow> saving an edit', () => {
  /** The `save` the row gives its form, got by rendering the row open and reading the form element's props. */
  function saver() {
    press('Edit');
    at = 0;
    const tree = NoteRow({ session: 'ws-1', note: NOTE, label: '09:30', bounds: { start: 0, end: null }, now: NOW, onChanged, onRemoved }) as unknown as { props: { children: Found | Found[] } };
    const form = (Array.isArray(tree.props.children) ? tree.props.children : [tree.props.children])[0] as Found;
    return form.props.save as (values: { text: string; at: Date }) => Promise<string | null>;
  }

  it('sends only the text where only the text changed, and tells the page the note Hatch wrote', async () => {
    const answer = await saver()({ text: '  Reworded  ', at: new Date(2026, 11, 5, 9, 30) });

    expect(answer).toBeNull();
    expect(changeNote).toHaveBeenCalledWith('ws-1', 'n1', { text: 'Reworded' });
    expect(onChanged).toHaveBeenCalledWith({ id: 'n1', at: NOTE.at, text: 'Reworded' });
  });

  it('sends only the time where only the time changed, as an ISO moment', async () => {
    const later = new Date(2026, 11, 5, 10, 5);
    await saver()({ text: 'Fixed the door', at: later });

    expect(changeNote).toHaveBeenCalledWith('ws-1', 'n1', { at: later.toISOString() });
  });

  it('does not move a note\'s seconds by saving its text', async () => {
    await saver()({ text: 'Reworded', at: new Date(2026, 11, 5, 9, 30) });

    expect(changeNote.mock.calls[0][2]).toEqual({ text: 'Reworded' });
  });

  it('sends nothing where nothing changed, and closes the form', async () => {
    const answer = await saver()({ text: 'Fixed the door', at: new Date(2026, 11, 5, 9, 30) });

    expect(answer).toBeNull();
    expect(changeNote).not.toHaveBeenCalled();
    expect(onChanged).not.toHaveBeenCalled();
    expect(html()).toContain('>Edit<');
  });

  it('answers Hatch\'s sentence of a refusal, for the form to show, and tells the page nothing', async () => {
    changeNote.mockResolvedValue({ kind: 'refused', sentence: 'A note lies within its session.' });

    expect(await saver()({ text: 'x', at: new Date(2026, 11, 5, 9, 30) })).toBe('A note lies within its session.');
    expect(onChanged).not.toHaveBeenCalled();
  });

  it('says a change needs signal in its own words', async () => {
    changeNote.mockResolvedValue({ kind: 'needs-signal' });

    expect(await saver()({ text: 'x', at: new Date(2026, 11, 5, 9, 30) })).toBe('Saving a note needs signal.');
  });

  it('closes the form once saved, showing the note again', async () => {
    await saver()({ text: 'Reworded', at: new Date(2026, 11, 5, 9, 30) });

    expect(html()).toContain('>Edit<');
  });
});
