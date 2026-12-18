import { TOP_LEVEL, barLabel, stageOf } from '../lib/trl';
import type { LookCounts } from '../lib/trl';

/** An area's level as nine cells, filled up to it in the colour of the stage it
    has reached. It is one image to a screen reader, labelled in words. */
export function TrlBar({ level, counts }: { level: number; counts: LookCounts }) {
  const stage = stageOf(level);

  return (
    <div className="hatch-trl-bar" role="img" aria-label={barLabel({ level, counts })}>
      {Array.from({ length: TOP_LEVEL }, (_, i) => (
        <span
          key={i}
          className={
            stage !== null && i < level ? `hatch-trl-bar__cell hatch-trl-bar__cell--${stage.id}` : 'hatch-trl-bar__cell'
          }
        />
      ))}
    </div>
  );
}
