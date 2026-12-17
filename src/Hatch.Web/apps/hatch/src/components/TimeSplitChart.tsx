import { useId, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent } from 'react';
import { ProjectMark } from '@hatch/ui';
import { projectLogoUrl } from '../lib/projectLogo';
import {
  REASONS,
  barSegments,
  hoursWords,
  reasonWords,
  rowValues,
  segmentLines,
  shareWords,
  ticketSegmentLines,
  ticketValues,
} from '../lib/timeSplit';
import type { BarSegment, Measure, Reason } from '../lib/timeSplit';
import { useWidth } from '../lib/useWidth';
import type { Project, TimeSplit, TimeSplitRow } from '../types';

/* The time split as bars: one row a project, one for the board, and one for
   the ticket the table has chosen. Each bar is one row's time cut into a
   segment per reason, told apart by a fill pattern as well as a colour.

   The bar measures its own width and draws at it, so text and pattern tiles
   keep their size from a phone to a desk. It is never given a 100-unit
   viewBox, and never `preserveAspectRatio="none"`, which would skew the
   patterns. */

/** The size the svg takes before it has been measured, and in static markup. */
const FALLBACK_WIDTH = 600;

/** The bar's height, in px. */
export const BAR_HEIGHT = 28;

/** The narrowest segment that carries its own value as text, in px. */
export const MIN_LABEL = 44;

/** The hover card's own footprint, matching its CSS `width` exactly. */
const CARD_WIDTH = 220;
const GAP = 12;

export type TimeSplitPattern = 'solid' | 'stripes-up' | 'stripes-down' | 'cross' | 'dots' | 'vertical' | 'horizontal';

/** How each reason is filled, no two alike, so a bar can be read without its
    colours. */
export const REASON_PATTERN: Record<Reason, TimeSplitPattern> = {
  agent: 'solid',
  person: 'stripes-up',
  dependency: 'stripes-down',
  wip: 'cross',
  build: 'dots',
  train: 'vertical',
  runner: 'horizontal',
};

/** One fill pattern: a ground, and the stripes or dots over it. The colours
    come from CSS classes on the shapes, never from here. */
function ReasonPattern({ id, reason }: { id: string; reason: Reason }) {
  const kind = REASON_PATTERN[reason];
  const ink = `hatch-time-split-ink hatch-time-split-ink--${reason}`;
  const rotate = kind === 'stripes-up' || kind === 'cross' ? 'rotate(45)' : kind === 'stripes-down' ? 'rotate(-45)' : undefined;

  return (
    <pattern id={id} width={6} height={6} patternUnits="userSpaceOnUse" patternTransform={rotate}>
      <rect width={6} height={6} className={`hatch-time-split-ground hatch-time-split-ground--${reason}`} />
      {(kind === 'stripes-up' || kind === 'stripes-down' || kind === 'horizontal') && (
        <rect width={6} height={2.5} className={ink} />
      )}
      {kind === 'vertical' && <rect width={2.5} height={6} className={ink} />}
      {kind === 'cross' && (
        <>
          <rect width={6} height={1.5} className={ink} />
          <rect width={1.5} height={6} className={ink} />
        </>
      )}
      {kind === 'dots' && <circle cx={3} cy={3} r={1.4} className={ink} />}
    </pattern>
  );
}

/** A legend swatch drawn the way its segment is. */
function Swatch({ base, reason }: { base: string; reason: Reason }) {
  const id = `${base}-swatch-${reason}`;

  return (
    <svg className="hatch-time-split-swatch" width={22} height={14} viewBox="0 0 22 14" aria-hidden="true" focusable="false">
      <defs>
        <ReasonPattern id={id} reason={reason} />
      </defs>
      <rect
        className={`hatch-time-split-seg hatch-time-split-seg--${reason}`}
        x={0.5}
        y={0.5}
        width={21}
        height={13}
        fill={`url(#${id})`}
      />
    </svg>
  );
}

/** What each colour and pattern means, the seven reasons in the order the bars
    draw them. */
export function TimeSplitLegend() {
  const base = useId().replace(/:/g, '');

  return (
    <ul className="hatch-time-split-legend" aria-label="Reasons">
      {REASONS.map((reason) => (
        <li key={reason}>
          <Swatch base={base} reason={reason} />
          {reasonWords(reason)}
        </li>
      ))}
    </ul>
  );
}

/** One bar to draw: what names it, its segments, how a segment is worded and
    what the card says of it. `segments` is empty for a row with no tickets. */
interface Bar {
  id: string;
  mark: React.ReactNode;
  name: string;
  tickets: number | null;
  values: number[];
  /** What a segment carries as text, given it and the whole bar's values. */
  words: (segment: BarSegment, values: number[]) => string;
  lines: (reason: Reason) => string[];
}

interface Hover {
  id: string;
  reason: Reason;
  x: number;
  y: number;
  near: boolean;
}

const secondsShare = (segment: BarSegment, values: number[]): string =>
  shareWords(segment.value / values.reduce((sum, v) => sum + v, 0));

function rowBar(row: TimeSplitRow, project: Project | undefined, measure: Measure): Bar {
  const isBoard = row.key === null;
  const name = isBoard ? 'Board' : (row.key ?? '');

  return {
    id: isBoard ? 'board' : `project-${row.projectId}`,
    mark: project ? (
      <ProjectMark
        size="sm"
        letters={project.key}
        color={project.color}
        icon={project.icon}
        logoUrl={projectLogoUrl(project)}
        title={project.name}
      />
    ) : null,
    name,
    tickets: row.tickets,
    values: rowValues(row, measure),
    words: (segment) => (measure === 'share' ? shareWords(segment.value) : hoursWords(segment.value)),
    lines: (reason) => segmentLines(row, reason),
  };
}

function BarRow({
  bar,
  base,
  width,
  measured,
  onShow,
  onHide,
}: {
  bar: Bar;
  base: string;
  width: number;
  measured?: (element: HTMLElement | null) => void;
  onShow: (id: string, reason: Reason, x: number, y: number) => void;
  onHide: () => void;
}) {
  const segments = bar.tickets === 0 ? [] : barSegments(bar.values, width, MIN_LABEL);

  const onKeyDown = (event: ReactKeyboardEvent<SVGGElement>) => {
    if (event.key === 'Escape') onHide();
  };

  return (
    <div className={bar.id.startsWith('ticket-') ? 'hatch-time-split-row hatch-time-split-row--ticket' : 'hatch-time-split-row'}>
      <div className="hatch-time-split-name">
        {bar.mark}
        <span>{bar.name}</span>
      </div>

      <div className="hatch-time-split-bar" ref={measured}>
        {bar.tickets === 0 ? (
          <span className="text-muted">No tickets</span>
        ) : (
          <svg
            className="hatch-time-split-svg"
            viewBox={`0 0 ${width} ${BAR_HEIGHT}`}
            role="group"
            aria-label={`${bar.name}: where the time went`}
            onPointerLeave={onHide}
          >
            <defs>
              {REASONS.map((reason) => (
                <ReasonPattern key={reason} id={`${base}-${bar.id}-${reason}`} reason={reason} />
              ))}
            </defs>

            {segments.map((segment) => {
              const lines = bar.lines(segment.reason);
              const at = (event: ReactPointerEvent<SVGGElement>) => onShow(bar.id, segment.reason, event.clientX, event.clientY);

              return (
                <g
                  key={segment.reason}
                  tabIndex={0}
                  onPointerMove={at}
                  onPointerDown={at}
                  onFocus={(event) => {
                    const rect = event.currentTarget.getBoundingClientRect();
                    onShow(bar.id, segment.reason, rect.left + rect.width / 2, rect.top);
                  }}
                  onBlur={onHide}
                  onKeyDown={onKeyDown}
                >
                  <title>{lines.join(', ')}</title>
                  <rect
                    className={`hatch-time-split-seg hatch-time-split-seg--${segment.reason}`}
                    x={segment.x}
                    y={0}
                    width={segment.width}
                    height={BAR_HEIGHT}
                    fill={`url(#${base}-${bar.id}-${segment.reason})`}
                  />
                  {segment.label && (
                    <text
                      className="hatch-time-split-value"
                      x={segment.x + segment.width / 2}
                      y={BAR_HEIGHT / 2}
                      textAnchor="middle"
                      dominantBaseline="central"
                    >
                      {bar.words(segment, bar.values)}
                    </text>
                  )}
                </g>
              );
            })}
          </svg>
        )}
      </div>
    </div>
  );
}

/**
 * A bar a project and one for the board, and one more for the ticket the table
 * has chosen, under the board's. A pointer or a focus on a segment opens a
 * card of its figures beside it; Escape and blur close it.
 */
export function TimeSplitChart({
  answer,
  projects,
  measure,
  ticket,
}: {
  answer: TimeSplit;
  projects: Project[];
  measure: Measure;
  ticket: string | null;
}) {
  const base = useId().replace(/:/g, '');
  const [measured, width] = useWidth(FALLBACK_WIDTH);
  const root = useRef<HTMLDivElement | null>(null);
  const [hover, setHover] = useState<Hover | null>(null);

  const bars: Bar[] = [
    ...answer.projects.map((row) => rowBar(row, projects.find((p) => p.id === row.projectId), measure)),
    rowBar(answer.board, undefined, measure),
  ];

  const chosen = ticket === null ? undefined : answer.tickets.find((t) => t.key === ticket);
  if (chosen) {
    const values = ticketValues(chosen);
    bars.push({
      id: `ticket-${chosen.key}`,
      mark: null,
      name: chosen.key,
      tickets: null,
      values,
      words: secondsShare,
      lines: (reason) => ticketSegmentLines(values, reason),
    });
  }

  const show = (id: string, reason: Reason, x: number, y: number) => {
    const right = root.current?.getBoundingClientRect().right ?? Infinity;
    setHover({ id, reason, x, y, near: x >= right - CARD_WIDTH - GAP });
  };

  const hovered = hover ? bars.find((b) => b.id === hover.id) : undefined;

  return (
    <div className="hatch-time-split" ref={root}>
      {bars.map((bar, index) => (
        <BarRow
          key={bar.id}
          bar={bar}
          base={base}
          width={width}
          measured={index === 0 ? measured : undefined}
          onShow={show}
          onHide={() => setHover(null)}
        />
      ))}

      {hover && hovered && (
        <div
          className="hatch-time-split-card"
          aria-hidden
          style={{ top: hover.y + GAP, left: hover.near ? hover.x - GAP - CARD_WIDTH : hover.x + GAP }}
        >
          {hovered.lines(hover.reason).map((line) => (
            <div key={line}>{line}</div>
          ))}
        </div>
      )}
    </div>
  );
}
