import type { ComponentPropsWithRef } from 'react';
import { CLASS_OF } from '../lib/ambitionCards';
import type { CapabilityState } from '../types';

/** One capability's numbered dot, in the capability bar's colour for its state.
    The number is inside it, so it is told apart without its colour. It has no
    role or tab stop of its own: whoever draws it says whether it takes either. */
export function CapabilityDot({
  state,
  number,
  className,
  ...span
}: { state: CapabilityState; number: number } & ComponentPropsWithRef<'span'>) {
  const classes = ['hatch-capability-dot', `hatch-capability-dot--${CLASS_OF[state]}`];
  if (className) classes.push(className);

  return (
    <span {...span} className={classes.join(' ')}>
      {number}
    </span>
  );
}
