import { describe, expect, it } from 'vitest';
import type { Aside, QueuedChange } from '../keep/changes';
import { questionsFrom } from './clashQuestions';

const handoff: QueuedChange = {
  seq: 1,
  id: 'c1',
  madeAt: 1000,
  list: 'AAA',
  kind: 'handoff',
  todo: 'AAA-1',
  to: { kind: 'person', id: 'p2' },
  note: 'over to you',
  was: null,
};

const clash = (sent: unknown, now: unknown): Aside => ({
  id: 'c1',
  seq: 1,
  at: 1,
  change: handoff,
  why: { kind: 'clash', held: [{ field: 'assignee', sent, now, by: 'Ada', at: '2026-12-05T10:00:00Z' }] },
});

const titles = new Map([['AAA-1', 'Buy milk']]);

describe('a hand-off clash', () => {
  it('names the person it was handed to, which Hatch sends as an id alone', () => {
    const [question] = questionsFrom([clash({ to: { kind: 'person', id: 'p2' }, note: 'over to you' }, { kind: 'person', id: 'p3', name: 'Ada' })], titles, undefined, new Map([['p2', 'Theo']]));

    expect(question).toMatchObject({
      kind: 'clash',
      asideId: 'c1',
      field: 'assignee',
      todo: 'Buy milk',
      todoKey: 'AAA-1',
      sent: { to: { kind: 'person', id: 'p2', name: 'Theo' }, note: 'over to you' },
      now: { kind: 'person', id: 'p3', name: 'Ada' },
      by: 'Ada',
    });
  });

  it('gives no name for somebody the lists do not know', () => {
    const [known, unknown] = [
      questionsFrom([clash({ to: { kind: 'person', id: 'p2' }, note: '' }, null)], titles, undefined, new Map()),
      questionsFrom([clash({ to: { kind: 'person', id: 'p2' }, note: '' }, null)], titles),
    ];

    expect(known[0]).toMatchObject({ sent: { to: { id: 'p2', name: '' } } });
    expect(unknown[0]).toMatchObject({ sent: { to: { id: 'p2', name: '' } } });
  });

  it('leaves what is there now, and any other field, as Hatch sent it', () => {
    const edit: Aside = {
      id: 'c2',
      seq: 2,
      at: 1,
      change: { seq: 2, id: 'c2', madeAt: 1000, list: 'AAA', kind: 'edit', todo: 'AAA-1', fields: { title: { to: 'Mine' } } },
      why: { kind: 'clash', held: [{ field: 'title', sent: 'Mine', now: 'Theirs', by: 'Ada', at: null }] },
    };

    expect(questionsFrom([edit], titles, undefined, new Map([['p2', 'Theo']]))[0]).toMatchObject({ sent: 'Mine', now: 'Theirs' });
  });
});
