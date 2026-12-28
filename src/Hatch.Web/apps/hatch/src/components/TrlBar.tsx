import type { LevelLabel } from '../lib/readinessLadder';
import { TOP_LEVEL, barLabel, stageOf } from '../lib/trl';
import type { BarGoal, LookCounts } from '../lib/trl';

/** An area's level as nine cells, filled up to it in the colour of the stage it
    has reached. Where the area has a goal, each cell above the level up to the goal is hatched - the gap - and the
    goal's own cell carries a mark at its right edge, in the colour of where the goal stands. It is one image to a
    screen reader, labelled in words. */
export function TrlBar({
  level,
  counts,
  goal,
  label,
  stageName,
}: {
  level: number;
  counts: LookCounts;
  goal?: BarGoal | null;
  /** What a level is called, and the stage as the project names it, where the project has a ladder. */
  label?: LevelLabel;
  stageName?: string;
}) {
  const stage = stageOf(level);

  return (
    <div className="hatch-trl-bar" role="img" aria-label={barLabel({ level, counts, goal, label, stageName })}>
      {Array.from({ length: TOP_LEVEL }, (_, i) => {
        const cell = i + 1;
        const classes = ['hatch-trl-bar__cell'];

        if (stage !== null && cell <= level) classes.push(`hatch-trl-bar__cell--${stage.id}`);
        if (goal && cell > level && cell <= goal.level) classes.push('hatch-trl-bar__cell--gap');
        if (goal && cell === goal.level) {
          classes.push('hatch-trl-bar__cell--goal');
          if (goal.met) classes.push('hatch-trl-bar__cell--goal-met');
          else if (goal.pastDate) classes.push('hatch-trl-bar__cell--goal-past');
        }

        return <span key={i} className={classes.join(' ')} />;
      })}
    </div>
  );
}
