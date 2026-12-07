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

describe('leaving a todo out of the client’s report, as it is kept', () => {
  const leave = (todoKey: string) => ({ kind: 'edit', todo: todoKey, fields: { leftOutOfReport: { to: true } } }) as const;
  const fields = (change: ReturnType<typeof prepare>) => (change.kind === 'edit' ? change.fields : null);

  it('says what the todo held when the person last saw it', () => {
    for (const was of [false, true]) {
      const seen: ShownTodo = { ...todo('AAA-3', 'Third'), leftOutOfReport: was };

      expect(fields(prepare(leave('AAA-3'), shownWith(seen)))).toEqual({ leftOutOfReport: { was, to: true } });
    }
  });

  it('says nothing of it for a copy kept before the flag was sent, which showed nothing to hold against', () => {
    expect(fields(prepare(leave('AAA-1'), shownWith()))?.leftOutOfReport).toStrictEqual({ to: true });
  });

  it('says nothing of it for a todo made on this phone, which Hatch has never held', () => {
    const made: ShownTodo = { ...todo('made-1', 'New'), leftOutOfReport: false, madeHere: true };

    expect(fields(prepare(leave('made-1'), shownWith(made)))?.leftOutOfReport).toStrictEqual({ to: true });
  });
});
