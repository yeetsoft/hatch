import { describe, expect, it, vi } from 'vitest';
import type { ListMember, TodoComment, TodoEvent, TodoGiven } from '../keep/types';
import { agentWords, copyDraft, draftLabel, draftOwner, isDraft, returnedDraft } from './drafts';

const at = '2026-12-05T09:00:00.123456+00:00';

const draft: TodoComment = { id: 4, author: 'mary-agent', body: 'Hi **Dana**', kind: 'draft', createdAt: at };

const handedBack = (name: string, when = at): TodoEvent => ({
  id: 1,
  actor: 'mary-agent',
  kind: 'assignee_changed',
  payload: { from: { kind: 'key', id: 'k1', name: 'mary-agent' }, to: { kind: 'person', id: 'p1', name } },
  at: when,
});

const members: ListMember[] = [
  { personId: 'p1', name: 'Mary', role: 'owner', agent: 'mary-agent' },
  { personId: 'p2', name: 'Theo', role: 'member', agent: null },
];

describe('isDraft', () => {
  it('is a comment of the kind draft, and no other', () => {
    expect(isDraft(draft)).toBe(true);
    expect(isDraft({ kind: 'comment' })).toBe(false);
  });
});

describe('draftOwner', () => {
  it('is whoever the todo was handed back to in the same save', () => {
    expect(draftOwner({ events: [handedBack('Mary')] }, draft)).toBe('Mary');
  });

  it('is not read from a hand-off made at some other time', () => {
    expect(draftOwner({ events: [handedBack('Theo', '2026-12-04T09:00:00Z')] }, draft)).toBeNull();
  });

  it('falls back to the member whose agent wrote it', () => {
    expect(draftOwner({ events: [] }, draft, members)).toBe('Mary');
  });

  it('is nobody where neither says', () => {
    expect(draftOwner({ events: [] }, { author: 'another-agent', createdAt: at }, members)).toBeNull();
  });
});

describe('draftLabel', () => {
  it('calls the reader’s own agent theirs', () => {
    expect(draftLabel('Mary', 'Mary')).toBe('Draft from your agent · not sent');
  });

  it('names whose agent to somebody else', () => {
    expect(draftLabel('Mary', 'Theo')).toBe('Draft from Mary’s agent · not sent');
  });

  it('says an agent where nobody can say whose', () => {
    expect(draftLabel(null, 'Mary')).toBe('Draft from an agent · not sent');
    expect(agentWords(null, undefined)).toBe('an agent');
  });

  it('says sent, with the day, once a person has said so, and no longer says not sent', () => {
    expect(draftLabel('Mary', 'Mary', '2026-12-07T09:30:00Z', 'Mary', 'UTC')).toBe('Draft from your agent · sent 7 Dec 2026');
    expect(draftLabel('Mary', 'Mary', null, null)).toBe('Draft from your agent · not sent');
    expect(draftLabel('Mary', 'Mary', undefined)).toBe('Draft from your agent · not sent');
  });

  it('names who said so where it was somebody else', () => {
    expect(draftLabel('Mary', 'Theo', '2026-12-07T09:30:00Z', 'Mary', 'UTC')).toBe('Draft from Mary’s agent · sent 7 Dec 2026 by Mary');
    expect(draftLabel('Mary', 'Mary', '2026-12-07T09:30:00Z', 'Theo', 'UTC')).toBe('Draft from your agent · sent 7 Dec 2026 by Theo');
  });
});

describe('returnedDraft', () => {
  const given: TodoGiven = { by: { kind: 'key', id: 'k1', name: 'mary-agent' }, at: '2026-12-05T09:00:00Z', commentId: 4 };

  it('is the draft a key gave the todo back with, and when', () => {
    expect(returnedDraft({ given, comments: [draft] })).toEqual({ comment: draft, since: Date.parse(given.at) });
  });

  it('is nothing for a todo a person gave, one given with no draft, or one nobody gave', () => {
    expect(returnedDraft({ given: { ...given, by: { kind: 'person', id: 'p2', name: 'Theo' } }, comments: [draft] })).toBeNull();
    expect(returnedDraft({ given, comments: [{ ...draft, kind: 'comment' }] })).toBeNull();
    expect(returnedDraft({ given: { ...given, commentId: null }, comments: [draft] })).toBeNull();
    expect(returnedDraft({ comments: [draft] })).toBeNull();
  });
});

describe('copyDraft', () => {
  it('puts the words on the clipboard as written, markup and all, and selects nothing', async () => {
    const writeText = vi.fn(() => Promise.resolve());
    const select = vi.fn();

    expect(await copyDraft('Hi **Dana**\n\n- one', { writeText }, select)).toBe('copied');
    expect(writeText).toHaveBeenCalledWith('Hi **Dana**\n\n- one');
    expect(select).not.toHaveBeenCalled();
  });

  it('asks for the write before anything is awaited, so it counts as the press', () => {
    const writeText = vi.fn(() => Promise.resolve());

    void copyDraft('words', { writeText }, () => {});

    expect(writeText).toHaveBeenCalledOnce();
  });

  it('selects the text to copy by hand where the browser refuses', async () => {
    const select = vi.fn();

    expect(await copyDraft('words', { writeText: () => Promise.reject(new Error('no')) }, select)).toBe('by-hand');
    expect(select).toHaveBeenCalledOnce();
  });

  it('selects the text where there is no clipboard at all', async () => {
    const select = vi.fn();

    expect(await copyDraft('words', undefined, select)).toBe('by-hand');
    expect(select).toHaveBeenCalledOnce();
  });
});
