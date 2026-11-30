import { useId, useLayoutEffect, useState, type CSSProperties, type RefObject } from 'react';
import { Callout, useCallout } from '@hatch/ui';
import { ForecastChip, ForecastDates, ForecastMarks, ForecastMove, Marked } from './AmbitionForecast';
import { CapabilityBar } from './AmbitionHeader';
import {
  EPIC_ROOM_PX,
  epicBar,
  epicChip,
  epicSentence,
  epicServes,
  epicStacked,
  epicStand,
  type EpicStand,
} from '../lib/ambitionEpics';
import {
  CAPSULE_MIN_PX,
  forecastLine,
  forecastSentence,
  isCut,
  laneForecast,
  phoneLine,
} from '../lib/ambitionForecast';
import {
  countWords,
  DOT_ROOM_PX,
  dotName,
  dotTip,
  drawnRanges,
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
} from '../lib/ambitionLanes';
import type { Reader } from '../lib/reportSettings';
import type { Scale } from '../lib/timeline';
import { usePhone } from '../lib/viewport';
import type { AmbitionProgressEpic, AmbitionReport, AmbitionReportRow, Status } from '../types';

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
 * started, the run since, a dot for each day capabilities were delivered, and
 * past today when it is likely to finish.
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
  statuses = [],
  paper = false,
}: {
  report: AmbitionReport | null;
  reader: Reader;
  now: Date;
  offsetMinutes: number;
  /** The board's columns, which say where each open epic stands. Until they
      land, or where the read fails, no epic row is drawn. */
  statuses?: Status[];
  /** On paper the chart is the desk's, whatever the window is wide. */
  paper?: boolean;
}) {
  const phone = usePhone();

  if (report === null || report.ambitions.length === 0) return null;

  return (
    <AmbitionLanesBody
      rows={report.ambitions}
      reader={reader}
      now={now}
      offsetMinutes={offsetMinutes}
      phone={phone && !paper}
      statuses={statuses}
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
  statuses = [],
}: {
  rows: AmbitionReportRow[];
  reader: Reader;
  now: Date;
  offsetMinutes: number;
  phone: boolean;
  /** The board's columns. With none, or on a phone, no epic row is drawn. */
  statuses?: Status[];
}) {
  const headingId = useId();
  const [measured, width] = useWidth(phone ? PHONE_WIDTH : DESK_WIDTH);
  const scale = laneAxis(rows, now, offsetMinutes);
  const drawn: Drawn = { reader, now, offsetMinutes, scale, width };
  const today = nowX(scale, now);
  /* The gutter past the lanes, for the day a finished ambition finished, or the
     end date of a range cut at the edge. */
  const after =
    !phone &&
    rows.some((row) => {
      const { likely } = drawnRanges(row);

      return row.finishedOn !== null || (likely !== null && isCut(likely, scale));
    });
  const outlined = rows.some((row) => drawnRanges(row).was !== null);
  /* Rows are for a desk with the columns in hand, and say nothing where no epic
     is open. */
  const epicRows = !phone && statuses.length > 0;
  const withEpics = epicRows && rows.some((row) => row.progress.openEpics.length > 0);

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
              : `hatch-ambition-lanes__chart${after ? ' hatch-ambition-lanes__chart--after' : ''}`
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
              const spoken = [
                laneSentence(row, reader, now, offsetMinutes),
                forecastSentence(row, reader, now, offsetMinutes),
              ];
              const sentence = <p className="hatch-visually-hidden">{spoken.filter(Boolean).join(' ')}</p>;
              /* The sentence says all of these, so they are not said twice. */
              const title = (
                <p className="hatch-ambition-lane__title" aria-hidden="true">
                  {progress.title}
                  {reader === 'team' && <span className="hatch-ambition-lane__key"> {progress.key}</span>}
                </p>
              );
              const line = forecastLine(row, reader, now, offsetMinutes);

              return phone ? (
                <li key={progress.key} className="hatch-ambition-lane">
                  {sentence}
                  <div className="hatch-ambition-lane__head">
                    {title}
                    <ForecastChip row={row} />
                  </div>
                  <div className="hatch-ambition-lane__plot">
                    <div aria-hidden="true">
                      <Axis ref={i === 0 ? measured : undefined} today={today} {...drawn} />
                    </div>
                    <Track row={row} phone {...drawn} />
                    <TodayLine x={today} />
                  </div>
                  <p className="hatch-ambition-lane__count" aria-hidden="true">
                    {phoneLine(row, reader, now, offsetMinutes)}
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
                    <ForecastChip row={row} />
                    {line && (
                      <p className="hatch-ambition-lane__likely-line" aria-hidden="true">
                        {line}
                      </p>
                    )}
                  </div>
                  <Track row={row} ended={finishedWords(row, now, offsetMinutes)} {...drawn} />
                  {epicRows && <Epics epics={progress.openEpics} statuses={statuses} today={today} {...drawn} />}
                </li>
              );
            })}
          </ul>
          {!phone && <TodayLine x={today} />}
        </div>
      </Callout.Group>

      <ul className="hatch-ambition-lanes__legend" aria-label="Legend">
        {LEGEND.filter(({ mark }) => (mark !== 'was' || outlined) && (mark !== 'epic' || withEpics)).map(({ mark, words }) => (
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

/** One lane's pane: the run so far, its dots and the likely finish past today.
    On a desk it also says the day it finished after the bar, the range's dates
    over the marks and how far it moved under them; a phone's draws the marks
    alone. */
function Track({
  row,
  ended = null,
  phone = false,
  reader,
  now,
  offsetMinutes,
  scale,
  width,
}: Drawn & { row: AmbitionReportRow; ended?: string | null; phone?: boolean }) {
  const bar = runBar(row, scale, now, offsetMinutes);
  const dots = laneDots(row.progress.deliveries, scale, now, offsetMinutes, inUnits(DOT_ROOM_PX, width));
  const forecast = laneForecast(row, reader, scale, now, offsetMinutes, inUnits(CAPSULE_MIN_PX, width));
  /* After the bar, or after the last dot where one stands further on. */
  const end = Math.max(bar ? bar.x + bar.width : 0, ...dots.map((dot) => dot.x));
  const endedX = finishedX(end, nowX(scale, now), inUnits(FINISHED_ROOM_PX, width));

  return (
    <div className="hatch-ambition-lane__track">
      {!phone && <ForecastDates forecast={forecast} />}
      <div className="hatch-ambition-lane__marks">
        {/* The run and its dots come first, and so take focus first. */}
        {bar && (
          <Marked
            className="hatch-ambition-lane__run"
            style={{ left: `${bar.x}%`, width: `${bar.width}%` }}
            words={bar.words}
          />
        )}
        {dots.map((dot) => (
          <Dot key={dot.days[0].day} dot={dot} reader={reader} now={now} offsetMinutes={offsetMinutes} />
        ))}
        <ForecastMarks forecast={forecast} end={!phone} />
        {ended && (
          <span className="hatch-ambition-lane__finished" style={{ left: `${endedX}%` }} aria-hidden="true">
            {ended}
          </span>
        )}
      </div>
      {!phone && <ForecastMove forecast={forecast} />}
    </div>
  );
}

/** The epics open under one lane, a row each in the order the read gives them.
    Each row takes the lane's own three columns, so its bar stands under the
    lane's marks: the title on the left, then a violet bar from the day the epic
    was filed to today, and after today's line a chip saying where it stands and
    which capabilities it serves. The sentence says all of it to a screen
    reader, so the rest is hidden from one. */
function Epics({
  epics,
  statuses,
  today,
  reader,
  now,
  offsetMinutes,
  scale,
  width,
}: Drawn & { epics: AmbitionProgressEpic[]; statuses: Status[]; today: number }) {
  if (epics.length === 0) return null;

  const stacked = epicStacked(today, inUnits(EPIC_ROOM_PX, width));

  return (
    <ul className="hatch-ambition-lane__epics">
      {epics.map((epic) => {
        const stand = epicStand(epic, statuses);
        const bar = epicBar(epic, stand, reader, scale, now, offsetMinutes);
        const serves = epicServes(epic, reader);

        return (
          <li key={epic.key} className="hatch-ambition-lane__epic">
            <p className="hatch-visually-hidden">{epicSentence(epic, stand, reader, now, offsetMinutes)}</p>
            <p className="hatch-ambition-lane__title hatch-ambition-lane__epic-title" aria-hidden="true">
              {epic.title}
              {reader === 'team' && <span className="hatch-ambition-lane__key"> {epic.key}</span>}
            </p>
            <div className="hatch-ambition-lane__epic-track">
              <Marked
                className={`hatch-ambition-lane__epic-bar${bar.cut ? ' hatch-ambition-lane__epic-bar--cut' : ''}`}
                style={{ left: `${bar.x}%`, width: `${bar.width}%` }}
                words={bar.words}
              />
              <div
                className={`hatch-ambition-lane__epic-stand${stacked ? ' hatch-ambition-lane__epic-stand--under' : ''}`}
                style={{ '--today': `${today}%` } as CSSProperties}
                aria-hidden="true"
              >
                <EpicChip stand={stand} words={epicChip(epic, stand, reader)} />
                {serves && <span className="hatch-ambition-lane__serves">{serves}</span>}
              </div>
            </div>
          </li>
        );
      })}
    </ul>
  );
}

/** Where an open epic stands, as a chip: a dot in the waiting colour or the
    epic violet, and the words. The lanes and the report's landed list both draw
    it, so the two cannot drift. */
export function EpicChip({ stand, words }: { stand: EpicStand; words: string }) {
  return (
    <span className="hatch-ambition-chip">
      <span
        className={`hatch-ambition-chip__dot ${
          stand === 'waiting' ? 'hatch-ambition-waiting' : 'hatch-ambition-lane__epic-dot'
        }`}
      />
      {words}
    </span>
  );
}

/** One capability in a dot's tooltip: its written name first, in bold, where it
    has one, then its statement. The space after the name is real, so a screen
    reader pauses there. */
export function TipCapability({ name, statement }: { name: string | null; statement: string }) {
  return (
    <li>
      {name ? (
        <>
          <span className="hatch-ambition-lanes__tip-name">{name}</span> {statement}
        </>
      ) : (
        statement
      )}
    </li>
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
                <TipCapability key={capability.id} name={capability.name} statement={capability.statement} />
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
