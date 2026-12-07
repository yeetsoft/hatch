/**
 * The five seconds a person has to undo a hand-off: `changeHold.ts`, for one.
 * The hand-off shows at once, and is queued when they run out, not before.
 */

import type { ChangeInput } from './changes';
import { createChangeHold, type ChangeHold } from './changeHold';
import type { LingerTimers } from '../lib/linger';

/** A hand-off as a caller makes it: what `keep.change` takes for one. */
export type HandoffInput = Extract<ChangeInput, { kind: 'handoff' }>;

export type HandoffHold = ChangeHold<HandoffInput>;

export const createHandoffHold = (options: { commit: (input: HandoffInput) => Promise<unknown>; timers: LingerTimers; ms?: number }): HandoffHold =>
  createChangeHold<HandoffInput>(options);
