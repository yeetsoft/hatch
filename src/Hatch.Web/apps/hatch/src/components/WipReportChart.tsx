import { useLayoutEffect, useRef, useState } from 'react';
import type { KeyboardEvent as ReactKeyboardEvent, PointerEvent as ReactPointerEvent, RefObject } from 'react';
import type { ReportWindow } from '../lib/reportWindow';
import { CHART_UNITS, type Scale } from '../lib/timeline';
import {
  areaPath,
  chartLabel,
  hoverLines,
  idleBars,
  idleTop,
  limitPath,
  plotTop,
  sliceTitle,
  stepIndexAt,
  stepSlots,
  type StepSlot,
} from '../lib/wipReport';
import { TimeRuler } from './TimeRuler';
import type { WipReport, WipReportSlice, WipReportStep } from '../types';

/** The hover card's own footprint, matching its CSS `width` exactly - a fixed
    width, not `max-width`, is what keeps the flip math below exact. */
const CARD_WIDTH = 220;
const GAP = 12;

/** The pattern a slice's parked stripe is filled with: horizontal stripes,
    drawn beneath the load area so only the stacked part above it shows -
    there is no second fill rule, the load area simply covers the rest. One
    id per slice, so two blocks on the same page never share a `<pattern>`. */
const patternId = (slice: WipReportSlice): string => `hatch-wip-stripes-${slice.types.join('-')}`;

/** The element this app measures to place paths in actual pixels - the
    first-render and server-render fallback (`renderToStaticMarkup` runs no
    effects) replaced by the element's own measured box the moment it mounts
    in a real DOM, as `CumulativeFlowChart`'s own `svgRef` is. */
function useMeasuredSize<T extends Element>(): [RefObject<T | null>, { width: number; height: number }] {
  const ref = useRef<T | null>(null);
  const [size, setSize] = useState({ width: 600, height: 200 });

  useLayoutEffect(() => {
    const el = ref.current;
    if (!el) return;

    const measure = () => {
      const rect = el.getBoundingClientRect();
      setSize((current) =>
        current.width === rect.width && current.height === rect.height ? current : { width: rect.width, height: rect.height },
      );
    };

    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(el);

    return () => observer.disconnect();
  }, []);

  return [ref, size];
}

/** One slice's block: its own y-scale area plot - load solid, parked hatched
    above it, the limit a dashed line - and beneath it the idle-runner strip,
    on the shared `slots`. Pointer move and pointer down both set the
    hovered step, so a tap works the same as a hover; focus sets the last
    step, ←/→ move it, blur and Escape clear it. */
function WipSliceBlock({ slice, steps, slots }: { slice: WipReportSlice; steps: WipReportStep[]; slots: StepSlot[] }) {
  const top = plotTop(slice);
  const [svgRef, size] = useMeasuredSize<SVGSVGElement>();
  const [idleRef, idleSize] = useMeasuredSize<SVGSVGElement>();
  const [pointer, setPointer] = useState<{ index: number; x: number; y: number } | null>(null);
  const [focused, setFocused] = useState<number | null>(null);

  const hoveredIndex = pointer?.index ?? focused;
  const hovered = hoveredIndex !== null ? { step: slice.steps[hoveredIndex], idle: steps[hoveredIndex].idleRunners } : null;

  const indexAt = (clientX: number): number | null => {
    if (!svgRef.current) return null;

    const rect = svgRef.current.getBoundingClientRect();
    const paneX = ((clientX - rect.left) / rect.width) * CHART_UNITS;

    return stepIndexAt(slots, paneX);
  };

  const onPointerMove = (event: ReactPointerEvent<SVGSVGElement>) => {
    const index = indexAt(event.clientX);
    setPointer(index === null ? null : { index, x: event.clientX, y: event.clientY });
  };

  const onPointerDown = (event: ReactPointerEvent<SVGSVGElement>) => {
    const index = indexAt(event.clientX);
    if (index !== null) setPointer({ index, x: event.clientX, y: event.clientY });
  };

  const onKeyDown = (event: ReactKeyboardEvent<SVGSVGElement>) => {
    if (event.key === 'ArrowLeft') {
      event.preventDefault();
      setFocused((i) => Math.max(0, (i ?? slice.steps.length) - 1));
    } else if (event.key === 'ArrowRight') {
      event.preventDefault();
      setFocused((i) => Math.min(slice.steps.length - 1, (i ?? -1) + 1));
    } else if (event.key === 'Escape') {
      setFocused(null);
    }
  };

  /** Where the card anchors for a step with no pointer of its own - a
      keyboard step - read off the slot's own middle, in client pixels. */
  const anchorFor = (index: number): { x: number; y: number } | null => {
    if (!svgRef.current) return null;

    const rect = svgRef.current.getBoundingClientRect();
    const slot = slots[index];

    return { x: rect.left + ((slot.x + slot.width / 2) / CHART_UNITS) * rect.width, y: rect.top };
  };

  const anchor = pointer ? { x: pointer.x, y: pointer.y } : focused !== null ? anchorFor(focused) : null;
  const near = anchor !== null && svgRef.current !== null && anchor.x >= svgRef.current.getBoundingClientRect().right - CARD_WIDTH - GAP;

  const loadValues = slice.steps.map((step) => step.load);
  const totalValues = slice.steps.map((step) => step.load + step.parked);
  const id = patternId(slice);
  const limitDrawn = limitPath(slice, slots, top, size.width, size.height);

  return (
    <div className="hatch-wip-report-block">
      <div className="hatch-wip-report-title">{sliceTitle(slice.types)}</div>

      <div className="hatch-wip-report-plot-wrap">
        <svg
          ref={svgRef}
          className="hatch-wip-report-plot"
          viewBox={`0 0 ${size.width} ${size.height}`}
          role="img"
          aria-label={chartLabel(slice)}
          tabIndex={0}
          onPointerMove={onPointerMove}
          onPointerDown={onPointerDown}
          onPointerLeave={() => setPointer(null)}
          onKeyDown={onKeyDown}
          onFocus={() => setFocused((i) => i ?? slice.steps.length - 1)}
          onBlur={() => setFocused(null)}
        >
          <defs>
            <pattern id={id} patternUnits="userSpaceOnUse" width={6} height={6} patternTransform="rotate(45)">
              <rect className="hatch-wip-report-stripe" x={0} y={0} width={3} height={6} />
            </pattern>
          </defs>

          <path className="hatch-wip-report-parked" fill={`url(#${id})`} d={areaPath(totalValues, slots, top, size.width, size.height)} />
          <path className="hatch-wip-report-load" d={areaPath(loadValues, slots, top, size.width, size.height)} />
          {limitDrawn !== '' && <path className="hatch-wip-report-limit" fill="none" d={limitDrawn} />}
        </svg>

        {hovered && anchor && (
          <div
            className="hatch-wip-report-card"
            aria-hidden
            style={{ top: anchor.y + GAP, left: near ? anchor.x - GAP - CARD_WIDTH : anchor.x + GAP }}
          >
            {hoverLines(hovered.step, hovered.idle).map((line) => (
              <div key={line}>{line}</div>
            ))}
          </div>
        )}
      </div>

      <svg
        ref={idleRef}
        className="hatch-wip-report-idle"
        viewBox={`0 0 ${idleSize.width} ${idleSize.height}`}
        role="img"
        aria-label={`Idle runners, up to ${idleTop(steps)}`}
      >
        {idleBars(steps, slots, idleSize.width, idleSize.height).map((bar, i) => (
          <rect
            key={steps[i].end}
            className="hatch-wip-report-idle-bar"
            x={bar.x}
            y={idleSize.height - bar.height}
            width={bar.width}
            height={bar.height}
          />
        ))}
      </svg>
    </div>
  );
}

/**
 * How full each WIP slice was over a window: a block per slice, each its own
 * area plot (load solid, parked hatched above it, the limit a dashed line)
 * on one shared time axis, with an idle-runner strip beneath it.
 *
 * Hand-cut SVG, as `CumulativeFlowChart` and `DecisionsChart` are. Everything
 * that could be wrong is in `lib/wipReport.ts` and tested there; this places
 * what that returns and wires up the pointer, tap and keyboard handling.
 */
export function WipReportChart({
  report,
  scale,
  offsetMinutes,
  locale,
  onFrame,
}: {
  report: WipReport;
  scale: Scale;
  offsetMinutes: number;
  locale?: string;
  onFrame: (window: ReportWindow) => void;
}) {
  const slots = stepSlots(report, scale);

  return (
    <div className="hatch-wip-report">
      <div className="hatch-timeline-pane">
        <div className="hatch-timeline-track">
          <TimeRuler scale={scale} offsetMinutes={offsetMinutes} locale={locale} onFrame={onFrame} />

          {report.slices.map((slice) => (
            <WipSliceBlock key={slice.types.join(',')} slice={slice} steps={report.steps} slots={slots} />
          ))}
        </div>
      </div>
    </div>
  );
}
