import { useId } from 'react';
import { PECK_MARK_EGG, PECK_MARK_TICK, PECK_MARK_TICK_WIDTH, PECK_MARK_VIEWBOX } from '../brand/peckMark';

export interface PeckMarkProps {
  /** Height. The width follows from the mark's 20 by 24 box. */
  size?: number;
  className?: string;
}

/**
 * The Peck mark - the done egg - with the egg in currentColor and the tick cut
 * out of it, so the tick shows whatever the mark sits on. Decoration, never a
 * control on its own: aria-hidden, with the text beside it naming whatever it
 * is attached to. The geometry is `../brand/peckMark.ts`'s.
 * Reached as `@hatch/ui/peckMarkIcon`, never from the barrel, which brings the
 * board's component styles with it.
 */
export function PeckMark({ size = 24, className }: PeckMarkProps) {
  const rawId = useId();
  const maskId = `peck-mark-${rawId.replace(/:/g, '')}`;

  return (
    <svg
      className={className}
      width={(size * 20) / 24}
      height={size}
      viewBox={PECK_MARK_VIEWBOX}
      aria-hidden="true"
      focusable="false"
    >
      {/* In a mask white keeps and black cuts: these are the mask's two
          values, never colours anybody sees. */}
      <mask id={maskId} maskUnits="userSpaceOnUse" x="0" y="0" width="20" height="24">
        <rect width="20" height="24" fill="white" />
        <path
          d={PECK_MARK_TICK}
          fill="none"
          stroke="black"
          strokeWidth={PECK_MARK_TICK_WIDTH}
          strokeLinecap="round"
          strokeLinejoin="round"
        />
      </mask>
      <path d={PECK_MARK_EGG} fill="currentColor" mask={`url(#${maskId})`} />
    </svg>
  );
}
