import type { ReactNode } from 'react';
import { useHolidayLook } from '../theme/holiday/context';
import { draw } from '../theme/holiday/draw';
import { iconsOf, type FlowRole } from '../theme/holiday/looks';

export interface ColumnMarkProps {
  /** The column's part in the flow: just left of where code gets written, where it gets written, or shipped. */
  role: FlowRole;
  /** What stands there with no look on: the column's dot. */
  fallback: ReactNode;
}

/**
 * What a column head wears where its dot stands. On a winter holiday it is that
 * look's icon for the column's role, 16 pixels, drawn in currentColor so the
 * column's own colour reaches it; with no look on, under forced colours or on a
 * quiet day, it is `fallback`. Decoration, as the dot is: aria-hidden, with the
 * column's name beside it.
 */
export function ColumnMark({ role, fallback }: ColumnMarkProps) {
  const nodes = iconsOf(useHolidayLook() ?? '')?.[role];
  if (!nodes) return <>{fallback}</>;

  return (
    <svg className="hatch-flow-icon" width="16" height="16" viewBox="0 0 16 16" aria-hidden="true" focusable="false">
      {nodes.map(draw)}
    </svg>
  );
}
