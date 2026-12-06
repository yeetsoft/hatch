import type { TodoFull } from '../keep/types';
import { formatDate } from './formatDate';

/**
 * How a todo reached the person who has it, for the Sort card and a page row:
 * "From Theo, 5 Dec 2026", and the note it came with, where there was one.
 * Null where nobody handed it over. `zone` is for a test to fix.
 */
export function givenWords(todo: Pick<TodoFull, 'given' | 'comments'>, zone?: string): { line: string; note: string | null } | null {
  const { given } = todo;
  if (!given) return null;
  const body = given.commentId === null ? undefined : todo.comments.find((comment) => comment.id === given.commentId)?.body;
  return { line: `From ${given.by.name}, ${formatDate(given.at, zone)}`, note: body?.trim() || null };
}
