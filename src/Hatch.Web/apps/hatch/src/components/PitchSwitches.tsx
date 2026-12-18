import { choiceParam, ORDERS, sameChoice, sourceItems } from '../lib/pitches';
import type { Choice } from '../lib/pitches';
import type { PitchOrder, PitchSourceCount } from '../types';

/* Two switches over the queue: whose pitches, and in what order. Their buttons
   are named by what they show, so none is called Decided, One at a time, Yes,
   No or Skip - the page's own buttons keep those names to themselves. */

/**
 * Whose pitches the queue shows: the project's own, or one outside source's,
 * each with how many wait. Drawn only where there is something to pick between.
 * The chosen one stays on the switch emptied, with a count of 0.
 */
export function PitchSourceSwitch({
  sources,
  choice,
  onPick,
}: {
  sources: PitchSourceCount[];
  choice: Choice;
  onPick: (choice: Choice) => void;
}) {
  const items = sourceItems(sources, choice);
  if (items.length < 2) return null;
  return (
    <div className="hatch-ballot-switch hatch-pitch-switch" role="group" aria-label="Whose pitches">
      {items.map((item) => (
        <button
          key={choiceParam(item.choice)}
          type="button"
          aria-pressed={sameChoice(item.choice, choice)}
          onClick={() => onPick(item.choice)}
        >
          {item.label} <span className="hatch-pitch-switch-count">{item.count}</span>
        </button>
      ))}
    </div>
  );
}

/** In what order the queue comes: oldest first, the agents' pick, or the most asked for. */
export function PitchOrderSwitch({ order, onPick }: { order: PitchOrder; onPick: (order: PitchOrder) => void }) {
  return (
    <div className="hatch-ballot-switch hatch-pitch-switch" role="group" aria-label="Order">
      {ORDERS.map((o) => (
        <button key={o.order} type="button" aria-pressed={o.order === order} onClick={() => onPick(o.order)}>
          {o.label}
        </button>
      ))}
    </div>
  );
}
