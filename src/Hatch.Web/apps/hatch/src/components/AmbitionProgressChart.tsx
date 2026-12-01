import type { CSSProperties } from 'react';
import { Callout } from '@hatch/ui';
import { Marked } from './AmbitionForecast';
import { progressChart, type ProgressChart } from '../lib/ambitionProgressChart';
import type { Reader } from '../lib/reportSettings';
import { useWidth } from '../lib/useWidth';
import type { AmbitionProgress } from '../types';

/** The width the plot is taken to be until it is measured: the first render's,
    and a static render's, which runs no effect. */
const DESK_WIDTH = 640;

/**
 * An ambition's capabilities delivered against the capabilities it holds, and
 * from today when it is likely to finish.
 *
 * The lines and the fan are one svg stretched over the plot. The words and the
 * marks with tooltips are elements placed in percent over it, since a tooltip
 * cannot stand in an svg. Every figure and every place is
 * `lib/ambitionProgressChart`'s answer; this puts them there.
 */
export function AmbitionProgressChart({
  progress,
  offsetMinutes,
  reader = 'client',
}: {
  progress: AmbitionProgress;
  offsetMinutes: number;
  reader?: Reader;
}) {
  const [measured, width] = useWidth(DESK_WIDTH);
  const chart = progressChart(progress, offsetMinutes, width, reader);

  return (
    <div className="hatch-ambition-chart">
      <div className="hatch-ambition-chart__frame">
        <div className="hatch-ambition-chart__side" aria-hidden="true">
          {chart.ticks.map(({ count, top }) => (
            <span key={count} className="hatch-ambition-chart__tick" style={{ top: `${top}%` }}>
              {count}
            </span>
          ))}
        </div>
        <div className="hatch-ambition-chart__plot" ref={measured}>
          <Lines chart={chart} />
          {chart.labels.map((label) => (
            <span
              key={label.day}
              className="hatch-ambition-chart__label"
              style={{
                top: `${label.top}%`,
                ...(label.anchor === 'start' ? { left: `${label.at}%` } : { right: `${100 - label.at}%` }),
              }}
              aria-hidden="true"
            >
              {label.words}
            </span>
          ))}
          {chart.end && (
            <span className="hatch-ambition-chart__end" style={{ top: `${chart.end.top}%` }} aria-hidden="true">
              {chart.end.words}
            </span>
          )}
          <Marks chart={chart} />
        </div>
        <div className="hatch-ambition-chart__months" aria-hidden="true">
          {chart.months.map((month) => (
            <span key={month.x} className="hatch-ambition-chart__month" style={{ left: `${month.x}%` }}>
              {month.label}
            </span>
          ))}
        </div>
      </div>

      <ul className="hatch-ambition-chart__legend" aria-label="Legend">
        {chart.legend.map(({ mark, words }) => (
          <li key={mark}>
            <span className={`hatch-ambition-chart__key hatch-ambition-chart__key--${mark}`} aria-hidden="true" />
            {words}
          </li>
        ))}
      </ul>
    </div>
  );
}

/** The fan, both step lines and today's line, and the sentence that says the
    whole chart to a screen reader. */
function Lines({ chart: { sentence, fan, delivered, scope, today } }: { chart: ProgressChart }) {
  return (
    <svg
      className="hatch-ambition-chart__lines"
      viewBox="0 0 100 100"
      preserveAspectRatio="none"
      role="img"
      aria-label={sentence}
    >
      {fan && <polygon className="hatch-ambition-chart__fan" points={fan.points} />}
      <path className="hatch-ambition-chart__tint" d={delivered.area} />
      <path className="hatch-ambition-chart__scope" d={scope.line} />
      <path className="hatch-ambition-chart__scope hatch-ambition-chart__scope--ahead" d={scope.ahead} />
      <path className="hatch-ambition-chart__delivered" d={delivered.line} />
      <line className="hatch-ambition-chart__today" x1={today} y1="0" x2={today} y2="100" />
    </svg>
  );
}

const upright = ({ x, top, height }: { x: number; top: number; height: number }): CSSProperties => ({
  left: `${x}%`,
  top: `${top}%`,
  height: `${height}%`,
});

/** Everything with a tooltip: the fan, the band, each step and the bar, each in
    front of the one before it. */
function Marks({ chart: { fan, band, steps, bar } }: { chart: ProgressChart }) {
  return (
    /* One group, so one tooltip is open at a time. */
    <Callout.Group>
      {fan && (
        <Marked
          className="hatch-ambition-chart__range"
          style={{ ...upright(fan), width: `${fan.width}%` }}
          words={fan.tip}
        />
      )}
      {band && (
        <Marked
          className={`hatch-ambition-chart__finish${band.cut ? ' hatch-ambition-chart__finish--cut' : ''}`}
          style={{ left: `${band.x}%`, width: `${band.width}%`, top: `${band.top}%` }}
          words={band.tip}
        />
      )}
      {steps.map((step) => (
        <Marked
          key={`${step.line}-${step.day}`}
          className="hatch-ambition-chart__step"
          style={upright(step)}
          words={step.tip}
        />
      ))}
      {bar && <Marked className="hatch-ambition-chart__bar" style={upright(bar)} words={bar.tip} />}
    </Callout.Group>
  );
}
