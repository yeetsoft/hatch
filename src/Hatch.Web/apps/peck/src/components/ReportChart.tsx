import { useId, useRef, useState, type KeyboardEvent } from 'react';
import type { ListReport } from '../keep/report';
import { AXIS_WIDTH, HEIGHT, inAndOutChart, type Bar, type Chart, type PlacedBucket } from '../lib/reportChart';
import type { Period } from '../lib/reportPeriod';
import { useWidth } from '../lib/useWidth';

/** The width the plot is given before it is measured, and where it cannot be. */
const FALLBACK = 320;
/** Where a number sits above the top of its bar, in px. */
const LIFT = 4;

function Figure({ bar, side, shown }: { bar: Bar; side: 'came-in' | 'went-out'; shown: boolean }) {
  if (!shown) return null;
  return (
    <text className={`peck-chart-number peck-chart-number--${side}`} x={bar.x + bar.width / 2} y={bar.y - LIFT} textAnchor="middle">
      {bar.value}
    </text>
  );
}

/** One day's, or week's, pair: came in at the left, went out at the right. Read as one picture, with the words of both. */
function Pair({
  bucket,
  chart,
  active,
  tab,
  setRef,
  onPoint,
  onLeave,
}: {
  bucket: PlacedBucket;
  chart: Chart;
  active: boolean;
  tab: boolean;
  setRef: (element: SVGGElement | null) => void;
  onPoint: () => void;
  onLeave: () => void;
}) {
  const shown = chart.showNumbers || active;
  return (
    <g
      ref={setRef}
      className="peck-chart-pair"
      role="img"
      aria-label={bucket.say}
      tabIndex={tab ? 0 : -1}
      data-active={active || undefined}
      onFocus={onPoint}
      onClick={onPoint}
      onPointerEnter={onPoint}
      onPointerLeave={(event) => {
        // A finger lifting leaves too, but its number stays until another is touched.
        if (event.pointerType === 'mouse') onLeave();
      }}
      onBlur={onLeave}
    >
      <rect className="peck-chart-slot" x={bucket.slot.x} y={0} width={bucket.slot.width} height={HEIGHT} />
      <rect className="peck-chart-bar peck-chart-bar--came-in" {...rectOf(bucket.inBar)} />
      <rect className="peck-chart-bar peck-chart-bar--went-out" {...rectOf(bucket.outBar)} />
      <Figure bar={bucket.inBar} side="came-in" shown={shown} />
      <Figure bar={bucket.outBar} side="went-out" shown={shown} />
      <text className="peck-chart-label" x={bucket.slot.x + bucket.slot.width / 2} y={chart.baseline + 17} textAnchor="middle">
        {bucket.label}
      </text>
    </g>
  );
}

const rectOf = (bar: Bar) => ({ x: bar.x, y: bar.y, width: bar.width, height: bar.height });

/**
 * Asks in and todos out, a pair of bars for each day (a week each, past 31
 * days). The chart's own code works out every place; this puts them down. One
 * tab stop: the arrows, Home and End move between pairs.
 */
export function ReportChart({ days, period, now }: { days: ListReport['days']; period: Period; now: Date }) {
  const [measure, width] = useWidth(FALLBACK + AXIS_WIDTH);
  const chart = inAndOutChart(days, period, Math.max(0, width - AXIS_WIDTH), now);
  const sentenceId = useId();
  const pairs = useRef<(SVGGElement | null)[]>([]);
  const [current, setCurrent] = useState(0);
  const [pointed, setPointed] = useState<number | null>(null);
  const at = Math.min(current, chart.buckets.length - 1);

  if (chart.empty) {
    return (
      <p className="peck-report-note">
        {chart.sentence}
      </p>
    );
  }

  const move = (event: KeyboardEvent) => {
    const last = chart.buckets.length - 1;
    const next = { ArrowLeft: at - 1, ArrowRight: at + 1, Home: 0, End: last }[event.key];
    if (next === undefined) return;
    event.preventDefault();
    const to = Math.max(0, Math.min(last, next));
    setCurrent(to);
    pairs.current[to]?.focus();
  };

  return (
    <div className="peck-chart" ref={measure}>
      <div className="peck-chart-frame" role="group" aria-label={chart.name} aria-describedby={sentenceId} onKeyDown={move}>
        <svg className="peck-chart-axis" width={AXIS_WIDTH} height={HEIGHT} aria-hidden="true">
          {chart.ticks.map((tick) => (
            <text key={tick.value} className="peck-chart-tick" x={AXIS_WIDTH - 6} y={tick.y} textAnchor="end" dominantBaseline="central">
              {tick.value}
            </text>
          ))}
        </svg>
        <div className="peck-chart-scroll">
          <svg className="peck-chart-plot" width={chart.plotWidth} height={HEIGHT} viewBox={`0 0 ${chart.plotWidth} ${HEIGHT}`}>
            {chart.ticks.slice(1).map((tick) => (
              <line key={tick.value} className="peck-chart-grid" x1={0} x2={chart.plotWidth} y1={tick.y} y2={tick.y} aria-hidden="true" />
            ))}
            <line className="peck-chart-baseline" x1={0} x2={chart.plotWidth} y1={chart.baseline} y2={chart.baseline} aria-hidden="true" />
            {chart.buckets.map((bucket, index) => (
              <Pair
                key={bucket.first}
                bucket={bucket}
                chart={chart}
                active={pointed === index}
                tab={index === at}
                setRef={(element) => {
                  pairs.current[index] = element;
                }}
                onPoint={() => {
                  setCurrent(index);
                  setPointed(index);
                }}
                onLeave={() => setPointed((was) => (was === index ? null : was))}
              />
            ))}
          </svg>
        </div>
      </div>
      <ul className="peck-chart-legend">
        {chart.legend.map((entry) => (
          <li key={entry.side}>
            <span className={`peck-chart-key peck-chart-key--${entry.side}`} aria-hidden="true" />
            {entry.label}
          </li>
        ))}
      </ul>
      <p className="peck-report-note peck-chart-sentence" id={sentenceId}>
        {chart.sentence}
      </p>
    </div>
  );
}

