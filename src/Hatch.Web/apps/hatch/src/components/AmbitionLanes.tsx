import { useId, useLayoutEffect, useState, type CSSProperties, type RefObject } from 'react';
import { Callout, useCallout } from '@hatch/ui';
import { CapabilityBar } from './AmbitionHeader';
import {
  countWords,
  DOT_ROOM_PX,
  dotName,
  dotTip,
  FINISHED_ROOM_PX,
  finishedWords,
  finishedX,
  inUnits,
  LANES_HEADING,
  laneAxis,
  laneDots,
  laneMonths,
  laneSentence,
  LEGEND,
  MONTH_ROOM_PX,
  nowX,
  runBar,
  type LaneDot,
  type RunBar,
} from '../lib/ambitionLanes';
import type { Reader } from '../lib/reportSettings';
import type { Scale } from '../lib/timeline';
import { usePhone } from '../lib/viewport';
import type { AmbitionReport, AmbitionReportRow } from '../types';

/** The width a lane is taken to be until it is measured: the first render's, and
    a static render's, which runs no effect. */
const DESK_WIDTH = 640;
const PHONE_WIDTH = 300;

/** The px width of the element the returned ref is put on, as it changes. Which
    dots would overlap depends on it. */
function useWidth(fallback: number): [(element: HTMLElement | null) => void, number] {
  const [element, setElement] = useState<HTMLElement | null>(null);
  const [width, setWidth] = useState<number | null>(null);

  useLayoutEffect(() => {
    if (!element) return;

    const measure = () => setWidth(element.getBoundingClientRect().width);

    measure();
    const observer = new ResizeObserver(measure);
    observer.observe(element);

    return () => observer.disconnect();
  }, [element]);

  return [setElement, width || fallback];
}

/**
 * One lane for each ambition the report counts, on one time axis: where each
 * started, the run since, and a dot for each day capabilities were delivered.
 * Under the figures, which say why there is nothing where there is nothing, so
 * this draws nothing for a report that is on its way, failed or empty.
 *
 * Which words, which dots and where each mark goes are `lib/ambitionLanes`'s
 * answers; this places them.
 */
export function AmbitionLanes({
  report,
  reader,
  now,
  offsetMinutes,
}: {
  report: AmbitionReport | null;
  reader: Reader;
  now: Date;
  offsetMinutes: number;
}) {
  const phone = usePhone();

  if (report === null || report.ambitions.length === 0) return null;

  return (
    <AmbitionLanesBody
      rows={report.ambitions}
      reader={reader}
      now={now}
      offsetMinutes={offsetMinutes}
      phone={phone}
    />
  );
}

/** What every part of a lane is drawn from. */
interface Drawn {
  reader: Reader;
  now: Date;
  offsetMinutes: number;
  scale: Scale;
  /** The lane's px width. */
  width: number;
}

/** The lanes drawn from props. On a desk they share one axis, with a column of
    titles to its left; on a phone each lane is a block with an axis of its
    own, every one the same. */
export function AmbitionLanesBody({
  rows,
  reader,
  now,
  offsetMinutes,
  phone,
}: {
  rows: AmbitionReportRow[];
  reader: Reader;
  now: Date;
  offsetMinutes: number;
  phone: boolean;
}) {
  const headingId = useId();
  const [measured, width] = useWidth(phone ? PHONE_WIDTH : DESK_WIDTH);
  const scale = laneAxis(rows, now, offsetMinutes);
  const drawn: Drawn = { reader, now, offsetMinutes, scale, width };
  const today = nowX(scale, now);
  const finished = !phone && rows.some((row) => row.finishedOn !== null);

  return (
    <section className="hatch-ambition-lanes" aria-labelledby={headingId}>
      <h3 className="hatch-ambition-lanes__heading" id={headingId}>
        {LANES_HEADING}
      </h3>

      {/* One group, so one tooltip is open at a time. */}
      <Callout.Group>
        <div
          className={
            phone
              ? 'hatch-ambition-lanes__blocks'
              : `hatch-ambition-lanes__chart${finished ? ' hatch-ambition-lanes__chart--finished' : ''}`
          }
        >
          {!phone && (
            <div className="hatch-ambition-lanes__top" aria-hidden="true">
              <Axis ref={measured} today={today} {...drawn} />
            </div>
          )}
          <ul className="hatch-ambition-lanes__list">
            {rows.map((row, i) => {
              const { progress } = row;
              const sentence = (
                <p className="hatch-visually-hidden">{laneSentence(row, reader, now, offsetMinutes)}</p>
              );
              /* The sentence says all of these, so they are not said twice. */
              const title = (
                <p className="hatch-ambition-lane__title" aria-hidden="true">
                  {progress.title}
                  {reader === 'team' && <span className="hatch-ambition-lane__key"> {progress.key}</span>}
                </p>
              );
              const ended = finishedWords(row, now, offsetMinutes);

              return phone ? (
                <li key={progress.key} className="hatch-ambition-lane">
                  {sentence}
                  {title}
                  <div className="hatch-ambition-lane__plot">
                    <div aria-hidden="true">
                      <Axis ref={i === 0 ? measured : undefined} today={today} {...drawn} />
                    </div>
                    <Track row={row} {...drawn} />
                    <TodayLine x={today} />
                  </div>
                  <p className="hatch-ambition-lane__count" aria-hidden="true">
                    {countWords(row, reader)}
                    {ended && ` · ${ended}`}
                  </p>
                </li>
              ) : (
                <li key={progress.key} className="hatch-ambition-lane">
                  {sentence}
                  <div className="hatch-ambition-lane__about">
                    {title}
                    <div aria-hidden="true">
                      <CapabilityBar counts={row.capabilities} reader={reader} legend={false} />
                      <p className="hatch-ambition-lane__count">{countWords(row, reader)}</p>
                    </div>
                  </div>
                  <Track row={row} ended={ended} {...drawn} />
                </li>
              );
            })}
          </ul>
          {!phone && <TodayLine x={today} />}
        </div>
      </Callout.Group>

      <ul className="hatch-ambition-lanes__legend" aria-label="Legend">
        {LEGEND.map(({ mark, words }) => (
          <li key={mark}>
            <span
              className={`hatch-ambition-lanes__mark hatch-ambition-lanes__mark--${mark}`}
              aria-hidden="true"
            />
            {words}
          </li>
        ))}
      </ul>
    </section>
  );
}

/** The top of a lane: the months, and under them the pill that heads today's
    line. The pill's place is CSS's to work out from where today is: centred on
    the line, and held inside the axis where today is near an end. */
function Axis({
  ref,
  today,
  scale,
  offsetMinutes,
  width,
}: Drawn & { ref?: (element: HTMLElement | null) => void; today: number }) {
  return (
    <div className="hatch-ambition-lanes__axis" ref={ref}>
      <div className="hatch-ambition-lanes__months">
        {laneMonths(scale, offsetMinutes, inUnits(MONTH_ROOM_PX, width)).map((month) => (
          <span key={month.x} className="hatch-ambition-lanes__month" style={{ left: `${month.x}%` }}>
            {month.label}
          </span>
        ))}
      </div>
      <div className="hatch-ambition-lanes__now">
        <span className="hatch-ambition-lanes__pill" style={{ '--today': `${today}%` } as CSSProperties}>
          Today
        </span>
      </div>
    </div>
  );
}

/** Today, as a line in the ink colour from under the pill down. */
function TodayLine({ x }: { x: number }) {
  return (
    <div className="hatch-ambition-lanes__today" aria-hidden="true">
      <span style={{ left: `${x}%` }} />
    </div>
  );
}

/** One lane's pane: the run so far, its dots, and on a desk the day it finished
    after the bar. */
function Track({
  row,
  ended = null,
  reader,
  now,
  offsetMinutes,
  scale,
  width,
}: Drawn & { row: AmbitionReportRow; ended?: string | null }) {
  const bar = runBar(row, scale, now, offsetMinutes);
  const dots = laneDots(row.progress.deliveries, scale, now, offsetMinutes, inUnits(DOT_ROOM_PX, width));
  /* After the bar, or after the last dot where one stands further on. */
  const end = Math.max(bar ? bar.x + bar.width : 0, ...dots.map((dot) => dot.x));
  const endedX = finishedX(end, nowX(scale, now), inUnits(FINISHED_ROOM_PX, width));

  return (
    <div className="hatch-ambition-lane__track">
      {bar && <Run bar={bar} />}
      {dots.map((dot) => (
        <Dot key={dot.days[0].day} dot={dot} reader={reader} now={now} offsetMinutes={offsetMinutes} />
      ))}
      {ended && (
        <span className="hatch-ambition-lane__finished" style={{ left: `${endedX}%` }} aria-hidden="true">
          {ended}
        </span>
      )}
    </div>
  );
}

/** The pale bar. It takes focus, so its tooltip opens from a keyboard too. */
function Run({ bar }: { bar: RunBar }) {
  const { id, open, anchorRef, hover, focus } = useCallout();

  return (
    <>
      <span
        className="hatch-ambition-lane__run"
        style={{ left: `${bar.x}%`, width: `${bar.width}%` }}
        ref={anchorRef as RefObject<HTMLSpanElement>}
        tabIndex={0}
        role="img"
        aria-label={bar.words}
        {...hover}
        {...focus}
      />
      <Callout id={id} anchor={anchorRef} open={open} heading={bar.words} />
    </>
  );
}

/** One green dot, with what was delivered in its tooltip. */
function Dot({
  dot,
  reader,
  now,
  offsetMinutes,
}: {
  dot: LaneDot;
  reader: Reader;
  now: Date;
  offsetMinutes: number;
}) {
  const { id, open, anchorRef, describedBy, hover, focus } = useCallout();
  const { heading, days } = dotTip(dot, reader, now, offsetMinutes);

  return (
    <>
      <span
        className="hatch-ambition-lane__dot"
        style={{ left: `${dot.x}%` }}
        ref={anchorRef as RefObject<HTMLSpanElement>}
        tabIndex={0}
        role="img"
        aria-label={dotName(dot, now, offsetMinutes)}
        aria-describedby={describedBy}
        {...hover}
        {...focus}
      >
        {dot.count}
      </span>
      <Callout id={id} anchor={anchorRef} open={open} heading={heading}>
        {days.map((day) => (
          <div key={day.day} className="hatch-ambition-lanes__tip-day">
            {days.length > 1 && <p className="hatch-ambition-lanes__tip-date">{day.day}</p>}
            <ul>
              {day.capabilities.map((capability) => (
                <li key={capability.id}>{capability.statement}</li>
              ))}
            </ul>
            {day.landed.length > 0 && (
              <>
                <p className="hatch-ambition-lanes__tip-landed">Landed</p>
                <ul>
                  {day.landed.map((epic) => (
                    <li key={epic.id}>
                      {epic.title}
                      {epic.key && <span className="hatch-ambition-lane__key"> {epic.key}</span>}
                    </li>
                  ))}
                </ul>
              </>
            )}
          </div>
        ))}
      </Callout>
    </>
  );
}
