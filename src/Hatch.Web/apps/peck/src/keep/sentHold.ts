/**
 * The five seconds a person has to undo saying a draft was sent: `changeHold.ts`,
 * for one. It shows at once as sent, and is queued when they run out, not before.
 * Nothing is sent either way: Undo only takes back what the person said.
 */

import type { ChangeInput } from './changes';
import { createChangeHold, type ChangeHold } from './changeHold';
import type { LingerTimers } from '../lib/linger';

/** Saying a draft was sent, as a caller makes it: what `keep.change` takes for one. */
export type SentInput = Extract<ChangeInput, { kind: 'sent' }>;

export type SentHold = ChangeHold<SentInput>;

export const createSentHold = (options: { commit: (input: SentInput) => Promise<unknown>; timers: LingerTimers; ms?: number }): SentHold =>
  createChangeHold<SentInput>(options);
