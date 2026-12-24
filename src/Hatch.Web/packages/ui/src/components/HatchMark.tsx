import { createElement, useId, type ReactNode } from 'react';
import { HATCH_MARK_BODY, HATCH_MARK_BOUNDS, HATCH_MARK_CAP, HATCH_MARK_VIEWBOX } from '../brand/hatchMark';
import { useHolidayLook } from '../theme/holiday/context';
import { costumeNodes, type SvgNode } from '../theme/holiday/egg';
import { emblemOf, eggOf } from '../theme/holiday/looks';

/* React spells a hyphenated attribute or property in camel case. */
const camelKeys = (record: Record<string, string>) =>
  Object.fromEntries(Object.entries(record).map(([key, value]) => [key.replace(/-([a-z])/g, (_, c: string) => c.toUpperCase()), value]));

const draw = (node: SvgNode, key: number): ReactNode =>
  createElement(node.tag, { ...camelKeys(node.attrs), key, style: node.style && camelKeys(node.style) }, node.children?.map(draw));

export interface HatchMarkProps {
  /** Width and height. 28 is the bar's. */
  size?: number;
  className?: string;
  /** Paints the egg instead of using currentColor. `true` runs --primary to
      --fill-to, the one coloured egg licensed inside an app document, the
      sign-in page's mark, with its far stop read from --fill-to so a holiday
      does not move it. `'bar'` runs --hatch-mark-from to --hatch-mark-to,
      the egg on the top bar's ground; under forced colours it is the link's
      own ink again, and in a holiday look it wears that look's costume, or has its emblem beside it. Off by default, so any other mark is unchanged. */
  gradient?: boolean | 'bar';
}

/**
 * The Hatch mark - the egg, hatching - drawn in currentColor so it takes the
 * ink of wherever it sits: --on-chrome on the bar, --ink on a page. It is
 * decoration, never a control on its own: aria-hidden, with the text beside
 * it naming whatever it is attached to. The geometry is ../brand/hatchMark.ts's;
 * this draws it and nothing else.
 *
 * `gradient` reads --primary/--fill-to (or, for 'bar', --hatch-mark-*)
 * directly, where hatchMarkSvg's own 'gradient' fill is a literal pair - that file generates assets fetched
 * outside any document, where no token is in scope.
 */
export function HatchMark({ size = 28, className, gradient = false }: HatchMarkProps) {
  const rawId = useId();
  const gradientId = `hatch-mark-${rawId.replace(/:/g, '')}`;
  const { x1, y1, x2, y2 } = HATCH_MARK_BOUNDS;
  const bar = gradient === 'bar';
  const [from, to] = bar ? ['--hatch-mark-from', '--hatch-mark-to'] : ['--primary', '--fill-to'];
  const holiday = useHolidayLook();
  const costume = bar && holiday ? eggOf(holiday) : undefined;
  const emblem = bar && holiday ? emblemOf(holiday) : undefined;
  const classes = [bar ? 'hatch-mark--bar' : '', className ?? ''].filter(Boolean).join(' ') || undefined;

  return (
    <svg
      className={classes}
      width={size}
      height={size}
      viewBox={HATCH_MARK_VIEWBOX}
      fill={gradient ? `url(#${gradientId})` : 'currentColor'}
      aria-hidden="true"
      focusable="false"
      /* A hat, a sparkle or an emblem may reach past the box. */
      style={costume ? { overflow: 'visible' } : undefined}
    >
      {costume ? (
        [...costumeNodes(costume, gradientId), ...(emblem ?? [])].map(draw)
      ) : (
        <>
          {gradient && (
            <defs>
              <linearGradient id={gradientId} gradientUnits="userSpaceOnUse" x1={x1} y1={y1} x2={x2} y2={y2}>
                <stop offset="0" style={{ stopColor: `var(${from})` }} />
                <stop offset="1" style={{ stopColor: `var(${to})` }} />
              </linearGradient>
            </defs>
          )}
          <path d={HATCH_MARK_CAP} />
          <path d={HATCH_MARK_BODY} />
        </>
      )}
    </svg>
  );
}
