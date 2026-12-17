import { moverChip, priorityMark, stateChip } from '../lib/trains';

/*
 * The small marks a ticket on a merge train wears. The rows of a line and the rules of the dialog draw them
 * through these, so a rule and a row cannot differ in colour or word.
 */

/** A ticket's state as a chip with words. A ticket going back wears an arrow before them. */
export function StateChip({ state }: { state: string }) {
  const chip = stateChip(state);
  return (
    <span className={`hatch-trains-chip hatch-flow-${chip.kind}`}>
      {state === 'going-back' && <span aria-hidden="true">{'↩ '}</span>}
      {chip.words}
    </span>
  );
}

/** A tag a ticket carries on its row: `head`, `fixes-trunk`, `pre-approved`. */
export function TagChip({ tag }: { tag: string }) {
  return <span className="hatch-trains-tag">{tag}</span>;
}

/** The mark a priority wears beside a key. Nothing for a normal one. */
export function PriorityMark({ priority }: { priority: string }) {
  const mark = priorityMark(priority);
  return mark ? <span className={`hatch-queue-marker hatch-trains-mark ${priority}`}>{mark}</span> : null;
}

/** The ring that says who moves a ticket next, with its letter. The row it stands in draws nobody in red. */
export function MoverRing({ kind }: { kind: string }) {
  return (
    <span className="hatch-trains-mover-ring" aria-hidden="true">
      {moverChip({ kind, words: '' }).letter}
    </span>
  );
}
