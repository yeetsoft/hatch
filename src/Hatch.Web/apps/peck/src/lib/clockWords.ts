import type { WorkOutcome } from '../keep/workSession';

/** What the person asked for, for the words of a refusal. */
export type ClockAction = 'in' | 'out' | 'start' | 'end' | 'note' | 'rounding' | 'session' | 'remove' | 'noteRemove' | 'lineRemove' | 'add' | 'attach';

const NEEDS_SIGNAL: Record<ClockAction, string> = {
  in: 'Clocking in needs signal.',
  out: 'Clocking out needs signal.',
  start: 'Moving the start needs signal.',
  end: 'Moving the end needs signal.',
  note: 'Saving a note needs signal.',
  rounding: 'Round hours needs signal.',
  session: 'Saving the session needs signal.',
  remove: 'Deleting the session needs signal.',
  noteRemove: 'Deleting a note needs signal.',
  lineRemove: 'Deleting a todo line needs signal.',
  add: 'Adding a session needs signal.',
  attach: 'Attach needs signal.',
};

/**
 * The sentence a call that did not work says, in Peck's words; null where it worked. A refusal is Hatch's own
 * sentence. Nothing on the phone changed in any of these cases.
 */
export function outcomeSentence(action: ClockAction, outcome: WorkOutcome): string | null {
  switch (outcome.kind) {
    case 'ok':
      return null;
    case 'needs-signal':
      return NEEDS_SIGNAL[action];
    case 'refused':
      return outcome.sentence;
    case 'signed-out':
      return 'Hatch has signed you out. Sign in, then try again.';
    case 'failed':
      return 'Hatch could not do that. Try again.';
  }
}
