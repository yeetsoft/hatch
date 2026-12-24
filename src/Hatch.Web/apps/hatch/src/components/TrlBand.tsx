import type { LevelLabel } from '../lib/readinessLadder';
import type { Stage } from '../lib/trl';

/** One stage of the scale as a tile: how many areas stand in it, its word and
    its levels, topped in its colour. A project's ladder gives the stage its own `name` and says *Level* for *TRL*;
    the colour stays the house stage's. */
export function TrlBand({ stage, count, label = 'TRL', name }: { stage: Stage; count: number; label?: LevelLabel; name?: string }) {
  return (
    <div className={`hatch-trl-band hatch-trl-band--${stage.id}`}>
      <span className="hatch-trl-band__count">{count}</span>
      <span className="hatch-trl-band__word">{name ?? stage.word}</span>
      <span className="hatch-trl-band__range">{stage.range.replace('TRL', label)}</span>
    </div>
  );
}
