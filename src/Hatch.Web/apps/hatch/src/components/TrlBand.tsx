import type { Stage } from '../lib/trl';

/** One stage of the scale as a tile: how many areas stand in it, its word and
    its levels, topped in its colour. */
export function TrlBand({ stage, count }: { stage: Stage; count: number }) {
  return (
    <div className={`hatch-trl-band hatch-trl-band--${stage.id}`}>
      <span className="hatch-trl-band__count">{count}</span>
      <span className="hatch-trl-band__word">{stage.word}</span>
      <span className="hatch-trl-band__range">{stage.range}</span>
    </div>
  );
}
