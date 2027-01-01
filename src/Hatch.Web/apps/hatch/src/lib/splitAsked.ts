/*
  What a ticket marked for a session to split says about itself: the few words
  on its card, the sentence under the mark, and who asked.

  Pure, like lib/parkedWords.ts.
*/
import { parkedAgo } from './parkedWords';

export interface SplitAskedFields {
  splitAskedAt?: string | null;
  splitAskedQuestion?: string | null;
  /** Only the single issue read carries it. */
  splitAskedBy?: string | null;
  /** Why no runner will take the mark. Only the single issue read carries it. */
  splitHeld?: string | null;
}

export interface SplitAskedWords {
  /** The words on the card, after the glyph. */
  mark: string;
  /** The first sentence, for the mark's title. */
  hover: string;
  /** What introduces the question on the line. */
  lead: string;
  /** The question's words, or null where it is gone. */
  question: string | null;
  /** Who asked and how long ago, as a sentence. */
  asked: string;
  /** The server's sentence where no runner will take it, or null. */
  held: string | null;
}

/** Null where the ticket is not marked. */
export function splitAskedWords(issue: SplitAskedFields, now: Date = new Date()): SplitAskedWords | null {
  if (!issue.splitAskedAt) return null;

  const question = issue.splitAskedQuestion?.trim() || null;
  const first = question?.split('\n')[0].trim() ?? null;
  const by = issue.splitAskedBy ? ` by ${issue.splitAskedBy}` : '';

  return {
    mark: 'to be split',
    hover: first ? `Waiting to be split at: ${first}` : 'Waiting to be split',
    lead: question ? 'Waiting to be split at:' : 'Waiting to be split.',
    question,
    asked: `Asked ${parkedAgo(issue.splitAskedAt, now)}${by}.`,
    held: issue.splitHeld ?? null,
  };
}
