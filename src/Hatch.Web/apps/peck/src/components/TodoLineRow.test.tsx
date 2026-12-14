import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import type { TodoLine } from '../keep/timeMonth';
import type { WorkOutcome } from '../keep/workSession';
import { buttonLabelled, flush, findAll } from './testHelpers';

/* There is no DOM here to render into, so `useState` is stood in for: each call keeps a slot, in order. */
let slots: unknown[] = [];
let at = 0;
vi.mock('react', async (original) => ({
  ...(await original<typeof import('react')>()),
  useState: (init: unknown) => {
    const index = at++;
    if (!(index in slots)) slots[index] = typeof init === 'function' ? (init as () => unknown)() : init;
    return [slots[index], (next: unknown) => (slots[index] = typeof next === 'function' ? (next as (was: unknown) => unknown)(slots[index]) : next)];
  },
}));

const deleteNote = vi.fn<(session: string, entry: string) => Promise<WorkOutcome>>();
vi.mock('../keep', () => ({ keep: { deleteNote: (...sent: [string, string]) => deleteNote(...sent) } }));
const go = vi.fn();
vi.mock('../lib/useRoute', () => ({ go: (to: string) => go(to) }));

const { TodoLineRow } = await import('./TodoLineRow');

const MADE: TodoLine = { id: 'l1', kind: 'todo_made', at: 1, todo: { key: 'ML-3', title: 'Fix the door', listKey: 'ML', listName: 'Home' } };
const onRemoved = vi.fn();

const row = (line: TodoLine = MADE, removable = true) => {
  at = 0;
  return TodoLineRow({ line, label: '09:30', ...(removable ? { session: 'ws-1', onRemoved } : {}) });
};
const html = (line: TodoLine = MADE, removable = true) => {
  at = 0;
  return renderToStaticMarkup(removable ? <TodoLineRow line={line} label="09:30" session="ws-1" onRemoved={onRemoved} /> : <TodoLineRow line={line} label="09:30" />);
};
const press = (label: string) => buttonLabelled(row(), label)!.props.onClick();

beforeEach(() => {
  slots = [];
  deleteNote.mockReset().mockResolvedValue({ kind: 'ok' });
  onRemoved.mockReset();
  go.mockReset();
});

describe('<TodoLineRow>', () => {
  it('reads Made in bold, the title as a link to the todo, and the time', () => {
    const drawn = html();

    expect(drawn).toContain('<strong class="peck-todo-line-word">Made</strong>');
    expect(drawn).toContain('>Fix the door</a>');
    expect(drawn).toContain('href="/peck/lists/ML/todos/ML-3"');
    expect(drawn).toContain('>09:30</time>');
  });

  it('reads Done for a todo finished', () => {
    expect(html({ ...MADE, kind: 'todo_done' })).toContain('>Done</strong>');
  });

  it('opens the todo in place on a plain click, and leaves other clicks to the browser', () => {
    const link = findAll(row(), 'a')[0];
    const preventDefault = vi.fn();

    link.props.onClick({ button: 0, preventDefault });
    expect(preventDefault).toHaveBeenCalled();
    expect(go).toHaveBeenCalledWith('/peck/lists/ML/todos/ML-3');

    go.mockReset();
    link.props.onClick({ button: 0, ctrlKey: true, preventDefault: vi.fn() });
    expect(go).not.toHaveBeenCalled();
  });

  it('says a todo the person can no longer see, with no link, key or title', () => {
    const drawn = html({ ...MADE, todo: null });

    expect(drawn).toContain('Made a todo you can no longer see');
    expect(drawn).not.toContain('href=');
    expect(drawn).not.toContain('<a');
    expect(html({ id: 'l2', kind: 'todo_done', at: 1, todo: null })).toContain('Done a todo you can no longer see');
  });

  it('has Delete and never Edit', () => {
    const drawn = html();

    expect(drawn).toContain('>Delete<');
    expect(drawn).not.toContain('Edit');
  });

  it('has no buttons where the screen gives no way to remove it', () => {
    expect(html(MADE, false)).not.toContain('<button');
  });

  it('asks once, saying the todo stays, and sends nothing yet', () => {
    press('Delete');

    expect(html()).toContain('Delete this line? The todo stays.');
    expect(deleteNote).not.toHaveBeenCalled();
    expect(buttonLabelled(row(), 'Keep')).toBeDefined();
  });

  it('puts the question away on Keep', () => {
    press('Delete');
    press('Keep');

    expect(html()).not.toContain('Delete this line?');
    expect(onRemoved).not.toHaveBeenCalled();
  });

  it('deletes on the second Delete, and tells the page', async () => {
    press('Delete');
    press('Delete');
    await flush();

    expect(deleteNote).toHaveBeenCalledWith('ws-1', 'l1');
    expect(onRemoved).toHaveBeenCalledWith('l1');
  });

  it('shows the sentence of a refusal and keeps the line', async () => {
    deleteNote.mockResolvedValue({ kind: 'refused', sentence: 'Not yours.' });
    press('Delete');
    press('Delete');
    await flush();

    expect(html()).toContain('Not yours.');
    expect(onRemoved).not.toHaveBeenCalled();
  });

  it('says a delete needs signal in its own words, and keeps the line', async () => {
    deleteNote.mockResolvedValue({ kind: 'needs-signal' });
    press('Delete');
    press('Delete');
    await flush();

    expect(html()).toContain('Deleting a todo line needs signal.');
    expect(onRemoved).not.toHaveBeenCalled();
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
