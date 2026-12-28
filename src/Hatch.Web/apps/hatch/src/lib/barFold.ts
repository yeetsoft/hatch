/**
 * How the top bar folds as it narrows: what each step draws, and which step
 * fits. Pure, so it is tested with no DOM; lib/useBarMeter.ts does the
 * measuring.
 *
 * A step is a number from 0 (nothing folded) to {@link LAST_STEP}, and each one
 * folds one thing more than the one before it.
 */

export const LAST_STEP = 9;

/** The room, in px, a step must leave over to count as fitting. */
export const FOLD_SLACK = 4;

/** What the bar draws at a step. */
export interface BarShape {
  /** The project level pills beside the project control. Step 1 drops them. */
  cluster: boolean;
  /** Track, Agents and Manage are behind the menu button. Step 2. */
  groupsFolded: boolean;
  /** New carries its word. Step 3 drops it. */
  newWord: boolean;
  /** The battery is its square. Step 4. */
  batterySquare: boolean;
  /** Attention is the robot with its dot. Step 5. */
  attentionSmall: boolean;
  /** Peck, the clocked-in mark, Search and the Assistant head the menu button's list. Step 6. */
  head: boolean;
  /** The project control is compact. Step 7. */
  scopeCompact: boolean;
  /** The battery is a row under the gear. Step 8. */
  batteryFolded: boolean;
  /** Attention is a row under the gear. Step 9. */
  robotFolded: boolean;
}

export function barShape(step: number): BarShape {
  return {
    cluster: step < 1,
    groupsFolded: step >= 2,
    newWord: step < 3,
    batterySquare: step >= 4,
    attentionSmall: step >= 5,
    head: step >= 6,
    scopeCompact: step >= 7,
    batteryFolded: step >= 8,
    robotFolded: step >= 9,
  };
}

/** What has been measured so far. */
export interface FoldTable {
  /** The step last measured. */
  step: number;
  /** The width, in px, the bar needs at that step. */
  need: number;
  /** `saves[s]` is the width step `s` saves over the step before it, where both have been measured. */
  saves: (number | undefined)[];
}

/** The table with one more measurement in it. Only two neighbouring steps say what a step saves. */
export function learn(table: FoldTable | null, step: number, need: number): FoldTable {
  const saves = [...(table?.saves ?? [])];
  if (table?.step === step - 1) saves[step] = table.need - need;
  if (table?.step === step + 1) saves[step + 1] = need - table.need;
  return { step, need, saves };
}

/**
 * The step to draw next, one away from the measured one at most: folds one
 * more while the bar does not fit, and unfolds one while the step before would
 * fit, or has never been measured. The saving is kept and not guessed from the
 * last width, so the bar cannot flip between two steps.
 */
export function pickStep(table: FoldTable, available: number): number {
  const fits = (width: number) => width + FOLD_SLACK <= available;
  const { step, need, saves } = table;

  if (!fits(need)) return Math.min(step + 1, LAST_STEP);
  if (step === 0) return 0;

  const saved = saves[step];
  return saved === undefined || fits(need + saved) ? step - 1 : step;
}
