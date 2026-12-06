import { describe, expect, it } from 'vitest';
import { prepare } from './prepare';
import { full, summary, todo } from './testKit';
import type { ShownList, ShownTodo } from './types';

/** List AAA as shown: AAA-1 has Mary, AAA-2 has nobody, and one todo was made on this phone. */
function shownWith(...extra: ShownTodo[]): ShownList[] {
  const base = full('AAA', 'a1', ['First', 'Second']);
  const open = [{ ...base.open[0], assignee: { kind: 'person', id: 'p1', name: 'Mary' } }, base.open[1], ...extra];
  return [{ key: 'AAA', myRole: 'owner', mark: 'a1', answeredAt: 0, list: summary('AAA'), full: { ...base, open } }];
}

const toTheo = (todoKey: string) => ({ kind: 'handoff', todo: todoKey, to: { kind: 'person', id: 'p2' }, note: 'over to you' }) as const;

describe('a hand-off as it is kept', () => {
  it('says who had the todo when the person last saw it, by kind and id alone', () => {
    expect(prepare(toTheo('AAA-1'), shownWith())).toEqual({ ...toTheo('AAA-1'), list: 'AAA', was: { kind: 'person', id: 'p1' } });
  });

  it('says nobody had it, with a null, for a todo with no assignee', () => {
    expect(prepare(toTheo('AAA-2'), shownWith())).toMatchObject({ list: 'AAA', was: null });
  });

  it('says nothing of who had a todo made on this phone, which Hatch has never held', () => {
    const made: ShownTodo = { ...todo('made-1', 'New'), madeHere: true };

    expect(prepare(toTheo('made-1'), shownWith(made))).not.toHaveProperty('was');
  });

  it('is refused for a todo the phone does not hold', () => {
    expect(() => prepare(toTheo('AAA-404'), shownWith())).toThrow('The phone holds no todo AAA-404.');
  });
});
