import { describe, expect, it } from 'vitest';
import type { TodoComment, TodoGiven } from '../keep/types';
import { givenWords } from './givenWords';

const comment = (id: number, body: string): TodoComment => ({ id, author: 'Theo', body, kind: 'comment', createdAt: '2026-12-05T09:00:00Z' });

const given = (commentId: number | null): TodoGiven => ({ by: { kind: 'person', id: 'p2', name: 'Theo' }, at: '2026-12-05T09:00:00Z', commentId });

describe('how a todo reached whoever has it', () => {
  it('says who gave it and on what day, and carries the note it came with', () => {
    const comments = [comment(1, 'unrelated'), comment(7, '  Over to you, the van is booked  ')];

    expect(givenWords({ given: given(7), comments, events: [] }, { zone: 'UTC' })).toEqual({ line: 'From Theo, 5 Dec 2026', note: 'Over to you, the van is booked' });
  });

  it('has no note where it came with none', () => {
    expect(givenWords({ given: given(null), comments: [comment(1, 'unrelated')], events: [] }, { zone: 'UTC' })).toEqual({ line: 'From Theo, 5 Dec 2026', note: null });
  });

  it('has no note where the comment is not among those kept, or says nothing', () => {
    expect(givenWords({ given: given(9), comments: [comment(1, 'unrelated')], events: [] }, { zone: 'UTC' })?.note).toBeNull();
    expect(givenWords({ given: given(1), comments: [comment(1, '   ')], events: [] }, { zone: 'UTC' })?.note).toBeNull();
  });

  it('is null where nobody gave it, and for a copy kept before it was sent', () => {
    expect(givenWords({ given: null, comments: [], events: [] })).toBeNull();
    expect(givenWords({ comments: [], events: [] })).toBeNull();
  });
});

describe('a todo that came back with a draft', () => {
  const at = '2026-12-05T09:00:00Z';
  const draft: TodoComment = { id: 4, author: 'mary-agent', body: '  Hi Dana, the fence is mended.  ', kind: 'draft', createdAt: at };
  const todo = {
    given: { by: { kind: 'key', id: 'k1', name: 'mary-agent' }, at, commentId: 4 },
    comments: [draft],
    events: [{ id: 1, actor: 'mary-agent', kind: 'assignee_changed', payload: { to: { kind: 'person', id: 'p1', name: 'Mary' } }, at }],
  };

  it('says it is a draft from the reader’s own agent, with the day and the draft', () => {
    expect(givenWords(todo, { ownerName: 'Mary', zone: 'UTC' })).toEqual({ line: 'Draft from your agent, 5 Dec 2026', note: 'Hi Dana, the fence is mended.', draft: true });
  });

  it('names whose agent to somebody else on the list', () => {
    expect(givenWords(todo, { ownerName: 'Theo', zone: 'UTC' })?.line).toBe('Draft from Mary’s agent, 5 Dec 2026');
  });
});
