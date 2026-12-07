import type { ListMember, TodoComment, TodoFull } from '../keep/types';
import { formatDate } from './formatDate';

/**
 * An agent's draft: words for the person to read and send themselves. Peck
 * shows it and copies it, and never sends it anywhere.
 */
export const isDraft = (comment: Pick<TodoComment, 'kind'>): boolean => comment.kind === 'draft';

type Obj = Record<string, unknown>;
const isObj = (value: unknown): value is Obj => typeof value === 'object' && value !== null;

/**
 * Whose agent wrote a draft, as the person's name. Hatch saves a draft and the
 * hand-back to its person together, so the `assignee_changed` event at the
 * draft's own time says who that was. Where that event is not among those kept,
 * the member whose agent has the author's name. Null where neither says.
 */
export function draftOwner(
  todo: Pick<TodoFull, 'events'>,
  comment: Pick<TodoComment, 'author' | 'createdAt'>,
  members: readonly ListMember[] = [],
): string | null {
  const at = Date.parse(comment.createdAt);
  for (const event of todo.events) {
    if (event.kind !== 'assignee_changed' || Date.parse(event.at) !== at) continue;
    const to = isObj(event.payload) ? event.payload.to : null;
    if (isObj(to) && typeof to.name === 'string' && to.name.trim()) return to.name;
  }
  return members.find((member) => member.agent === comment.author)?.name ?? null;
}

/** The agent as the reader calls it: "your agent", "Theo’s agent", or "an agent" where nobody can say whose. */
export function agentWords(owner: string | null, ownerName: string | undefined): string {
  if (owner === null) return 'an agent';
  return owner === ownerName ? 'your agent' : `${owner}’s agent`;
}

/**
 * The card's label: "Draft from your agent · not sent", or, once a person has said it was sent,
 * "Draft from your agent · sent 7 Dec 2026" - with "by Theo" where it was somebody else who said so.
 * Hatch sends nothing, so "sent" is only what a person said they did.
 */
export function draftLabel(owner: string | null, ownerName: string | undefined, sentAt?: string | null, sentBy?: string | null, zone?: string): string {
  const from = `Draft from ${agentWords(owner, ownerName)}`;
  if (!sentAt) return `${from} · not sent`;
  const by = sentBy && sentBy.trim() && sentBy !== ownerName ? ` by ${sentBy}` : '';
  return `${from} · sent ${formatDate(sentAt, zone)}${by}`;
}

/** The draft a todo came back with, and when (ms since the epoch); null where it did not come back with one. */
export function returnedDraft(todo: Pick<TodoFull, 'given' | 'comments'>): { comment: TodoComment; since: number } | null {
  const { given } = todo;
  if (!given || given.by.kind !== 'key') return null;
  const comment = todo.comments.find((one) => one.id === given.commentId);
  if (!comment || !isDraft(comment)) return null;
  const since = Date.parse(given.at);
  return { comment, since: Number.isFinite(since) ? since : 0 };
}

/**
 * Puts a draft on the clipboard as it was written. Where there is no clipboard,
 * or the browser refuses it, selects the text on screen instead and answers
 * `by-hand`. The write is asked for before anything is awaited, so it counts as
 * the person's own press.
 */
export async function copyDraft(
  body: string,
  clipboard: Pick<Clipboard, 'writeText'> | undefined,
  selectText: () => void,
): Promise<'copied' | 'by-hand'> {
  if (clipboard) {
    try {
      await clipboard.writeText(body);
      return 'copied';
    } catch {
      // Refused: the text is selected below.
    }
  }
  selectText();
  return 'by-hand';
}
