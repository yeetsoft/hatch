import { useId } from 'react';
import { PECK_MARK_EGG, PECK_MARK_TICK, PECK_MARK_TICK_WIDTH, PECK_MARK_VIEWBOX } from '../brand/peckMark';

export interface PeckMarkProps {
  /** Height. The width follows from the mark's 20 by 24 box. */
  size?: number;
  className?: string;
  /**
   * `ink` (the default) draws the egg in currentColor with the tick cut out.
   * `bar` draws it in Peck's own orange (`--peck-mark`) ticked in Peck's ink
   * (`--on-peck-mark`), for the board's bar; under forced colours App.css
   * shows the `ink` drawing instead, which the same mark carries.
   */
  paint?: 'ink' | 'bar';
}

/**
 * The Peck mark - the done egg - with the egg in currentColor and the tick cut
 * out of it, so the tick shows whatever the mark sits on. With `paint="bar"` it
 * is Peck's orange egg with an ink tick drawn on top, and the cut-out drawing
 * is kept beside it for forced colours. Decoration, never a control on its own:
 * aria-hidden, with the text beside it naming whatever it is attached to. The
 * geometry is `../brand/peckMark.ts`'s.
 * Reached as `@hatch/ui/peckMarkIcon`, never from the barrel, which brings the
 * board's component styles with it.
 */
export function PeckMark({ size = 24, className, paint = 'ink' }: PeckMarkProps) {
  const rawId = useId();
  const maskId = `peck-mark-${rawId.replace(/:/g, '')}`;
  const bar = paint === 'bar';
  const classes = [bar ? 'peck-mark--bar' : '', className ?? ''].filter(Boolean).join(' ') || undefined;

  const ink = (
    <>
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
    </>
  );

  return (
    <svg
      className={classes}
      width={(size * 20) / 24}
      height={size}
      viewBox={PECK_MARK_VIEWBOX}
      aria-hidden="true"
      focusable="false"
    >
      {bar ? (
        <>
          {/* A stroke cannot be cut out by CSS alone, and a var() in a paint
              attribute cannot be switched by a media query, so the bar draws
              two groups and App.css shows one. */}
          <g className="peck-mark__paint">
            <path d={PECK_MARK_EGG} style={{ fill: 'var(--peck-mark)' }} />
            <path
              d={PECK_MARK_TICK}
              fill="none"
              style={{ stroke: 'var(--on-peck-mark)' }}
              strokeWidth={PECK_MARK_TICK_WIDTH}
              strokeLinecap="round"
              strokeLinejoin="round"
            />
          </g>
          <g className="peck-mark__ink">{ink}</g>
        </>
      ) : (
        ink
      )}
    </svg>
  );
}
