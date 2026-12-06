import { describe, expect, it } from 'vitest';
import type { Aside, EditInput, QueuedChange } from '../keep/changes';
import { questionsFrom } from './clashQuestions';
import { fieldsNeedingYou, narrowTo } from './needsYou';

const edit = (todo: string, fields: EditInput): QueuedChange => ({
  seq: 1,
  id: 'c1',
  madeAt: 1,
  list: 'AAA',
  kind: 'edit',
  todo,
  fields,
});

const clash = (id: string, change: QueuedChange, ...fields: string[]): Aside => ({
  id,
  seq: 1,
  at: 1,
  change,
  why: { kind: 'clash', held: fields.map((field) => ({ field, sent: 'mine', now: 'theirs', by: 'Theo', at: null })) },
});

describe('fieldsNeedingYou', () => {
  const aside = [
    clash('a1', edit('AAA-1', { title: { to: 'Mine' }, dueAt: { to: '2026-12-24' } }), 'title', 'dueAt'),
    clash('a2', edit('AAA-2', { source: { to: {} } }), 'source'),
  ];

  it('is the fields of this todo with a clash waiting, and no other todo’s', () => {
    expect(fieldsNeedingYou(aside, ['AAA-1'])).toEqual(new Set(['title', 'dueAt']));
    expect(fieldsNeedingYou(aside, ['AAA-2'])).toEqual(new Set(['source']));
  });

  it('is nothing for a todo with none', () => {
    expect(fieldsNeedingYou(aside, ['AAA-3']).size).toBe(0);
  });

  it('finds a clash under the id of the make as well as the key', () => {
    expect(fieldsNeedingYou(aside, ['AAA-9', 'AAA-2'])).toEqual(new Set(['source']));
  });

  it('is not moved by a refusal, which is the strip’s to tell', () => {
    const refused: Aside = { id: 'r1', seq: 2, at: 1, change: edit('AAA-1', { title: { to: 'x' } }), why: { kind: 'refused', reason: 'no' } };
    expect(fieldsNeedingYou([refused], ['AAA-1']).size).toBe(0);
  });
});

describe('narrowTo', () => {
  const questions = questionsFrom(
    [
      clash('a1', edit('AAA-1', { title: { to: 'Mine' }, dueAt: { to: '' } }), 'title', 'dueAt'),
      clash('a2', edit('AAA-2', { title: { to: 'Other' } }), 'title'),
    ],
    new Map(),
  );

  it('keeps one field of one todo', () => {
    expect(narrowTo(questions, ['AAA-1'], 'dueAt').map((q) => [q.asideId, q.field])).toEqual([['a1', 'dueAt']]);
  });

  it('keeps every field of the todo where none is named', () => {
    expect(narrowTo(questions, ['AAA-1']).map((q) => q.field)).toEqual(['title', 'dueAt']);
  });
});
