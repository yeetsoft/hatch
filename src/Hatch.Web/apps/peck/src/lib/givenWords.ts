import type { ListMember, TodoFull } from '../keep/types';
import { agentWords, draftOwner, returnedDraft } from './drafts';
import { formatDate } from './formatDate';

/**
 * How a todo reached the person who has it, for the Sort card and a page row:
 * "From Theo, 5 Dec 2026", and the note it came with, where there was one. One
 * that came back with a draft says "Draft from your agent, 5 Dec 2026", with
 * the draft for its note and `draft` set. Null where nobody handed it over.
 * `zone` is for a test to fix.
 */
export function givenWords(
  todo: Pick<TodoFull, 'given' | 'comments' | 'events'>,
  { members, ownerName, zone }: { members?: readonly ListMember[]; ownerName?: string; zone?: string } = {},
): { line: string; note: string | null; draft?: true } | null {
  const { given } = todo;
  if (!given) return null;
  const day = formatDate(given.at, zone);

  const back = returnedDraft(todo);
  if (back) {
    const agent = agentWords(draftOwner(todo, back.comment, members), ownerName);
    return { line: `Draft from ${agent}, ${day}`, note: back.comment.body.trim() || null, draft: true };
  }

  const body = given.commentId === null ? undefined : todo.comments.find((comment) => comment.id === given.commentId)?.body;
  return { line: `From ${given.by.name}, ${day}`, note: body?.trim() || null };
}
