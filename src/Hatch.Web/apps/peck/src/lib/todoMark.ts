/**
 * Where one todo stands, for the mark beside it: which of four forms it takes,
 * and the words for what was done to it. Nothing here reads anything; it is
 * handed what was read.
 */
import { todoOf, type Aside, type Waiting, type What } from '../keep/changes';
import type { SendState } from '../keep/send';

export type MarkForm = 'needs-you' | 'sending' | 'on-this-phone' | 'sent';

/** How long the mark says a change was sent before it goes. */
export const SENT_LINGERS_MS = 4000;

/**
 * The todos that changes held for the person are about. A change that only names
 * a todo as a neighbour, or as the line today follows, holds nothing of it back.
 */
export function asideTodos(aside: readonly Aside[]): Set<string> {
  return new Set(aside.map((one) => todoOf(one.change)).filter((todo) => todo !== null));
}

/** Whether the sender says it has sent, under any of the names a todo goes by. */
export function wasSent(sendState: SendState, keys: readonly string[]): boolean {
  return keys.some((key) => sendState.todos[key] === 'sent');
}

/**
 * The first form that applies: needs you, sending, on this phone, sent. Null
 * where none does. `keys` are the names the todo goes by: its key, and, for one
 * made on this phone, the id of the change that made it.
 *
 * A sender that is waiting to retry, or signed out, still names the todos of the
 * batch it could not post. Those are on this phone, not on their way.
 */
export function markFormOf({
  waiting,
  sendState,
  asideKeys,
  keys,
}: {
  waiting: Waiting;
  sendState: SendState;
  asideKeys: ReadonlySet<string>;
  keys: readonly string[];
}): MarkForm | null {
  if (keys.some((key) => asideKeys.has(key) || sendState.todos[key] === 'set-aside')) return 'needs-you';
  if (sendState.state === 'sending' && keys.some((key) => sendState.todos[key] === 'sending')) return 'sending';
  if (waiting.count > 0) return 'on-this-phone';
  return wasSent(sendState, keys) ? 'sent' : null;
}

const WORDS: Record<What, string> = {
  done: 'Done',
  added: 'Added',
  renamed: 'Renamed',
  edited: 'Edited',
  dropped: 'Dropped',
  reopened: 'Reopened',
  moved: 'Moved',
  commented: 'Commented',
  filed: 'Filed',
  assigned: 'Assigned',
  waited: 'Waits',
  stopped: 'Stopped waiting',
  timed: 'Timed',
  handedOff: 'Handed off',
  sent: 'Draft sent',
};

/** What was done, as the mark says it, with nothing to follow it but the time. */
export function markWords(what: What): string {
  return WORDS[what];
}
