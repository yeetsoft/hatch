import type { CSSProperties, RefObject } from 'react';
import { Callout, useCallout } from '@hatch/ui';
import { forecastChip, type ChipTone, type LaneForecast } from '../lib/ambitionForecast';
import type { AmbitionReportRow } from '../types';

/* A report lane's chip and the marks past today: the dotted line, the likely
   range, where it stood, and how far it moved. Which words and where each mark
   goes are `lib/ambitionForecast`'s answers; this places them. */

/** A mark with a tooltip of one line. It takes focus, so the tooltip opens from
    a keyboard too. */
export function Marked({ className, style, words }: { className: string; style: CSSProperties; words: string }) {
  const { id, open, anchorRef, hover, focus } = useCallout();

  return (
    <>
      <span
        className={className}
        style={style}
        ref={anchorRef as RefObject<HTMLSpanElement>}
        tabIndex={0}
        role="img"
        aria-label={words}
        {...hover}
        {...focus}
      />
      <Callout id={id} anchor={anchorRef} open={open} heading={words} />
    </>
  );
}

/** How the likely finish moved, in words; the dot's colour goes with them. The
    lane's sentence says it to a screen reader, so this does not. */
export function ForecastChip({ row }: { row: AmbitionReportRow }) {
  const chip = forecastChip(row);

  return chip && <Chip words={chip.words} tone={chip.tone} />;
}

/** A chip: a coloured dot and its words, in one of the capability bar's four
    colours. Hidden from a screen reader by default, for a lane whose sentence
    has said it already; `spoken` leaves it to be read, for a card that has no
    such sentence. `dotClass` names the dot's own class where it is not one of
    the four. */
export function Chip({
  words,
  tone,
  spoken = false,
  dotClass,
}: {
  words: string;
  tone?: ChipTone;
  spoken?: boolean;
  dotClass?: string;
}) {
  return (
    <span className="hatch-ambition-chip" aria-hidden={spoken ? undefined : true}>
      <span className={`hatch-ambition-chip__dot ${dotClass ?? (tone ? `hatch-ambition-${tone}` : '')}`} />
      {words}
    </span>
  );
}

/** A label centred on `at`, a percent of the lane, and held inside it: the same
    share of the label stands left of the point as of the lane. */
function Label({ at, words }: { at: number; words: string }) {
  return (
    <span className="hatch-ambition-lane__label" style={{ left: `${at}%`, transform: `translateX(-${at}%)` }}>
      {words}
    </span>
  );
}

const placed = ({ x, width }: { x: number; width: number }): CSSProperties => ({ left: `${x}%`, width: `${width}%` });

/** Over a lane's marks: the likely range's dates, or that it is too early to say. */
export function ForecastDates({ forecast: { ahead, range } }: { forecast: LaneForecast }) {
  let label: { at: number; words: string } | null = null;
  if (range) label = { at: range.x + range.width / 2, words: range.dates };
  else if (ahead?.words) label = { at: ahead.x + ahead.width / 2, words: ahead.words };

  return (
    label && (
      <div className="hatch-ambition-lane__dates" aria-hidden="true">
        <Label {...label} />
      </div>
    )
  );
}

/** Among a lane's marks: the dotted line, where the range stood, the range, and
    where a desk has room for it, the end date of one cut at the edge. */
export function ForecastMarks({ forecast, end }: { forecast: LaneForecast; end: boolean }) {
  const { ahead, range, outline } = forecast;

  return (
    <>
      {ahead &&
        (ahead.tip ? (
          <Marked
            className="hatch-ambition-lane__ahead hatch-ambition-lane__ahead--faded"
            style={placed(ahead)}
            words={ahead.tip}
          />
        ) : (
          <span className="hatch-ambition-lane__ahead" style={placed(ahead)} aria-hidden="true" />
        ))}
      {outline && (
        <Marked
          className={`hatch-ambition-lane__was${outline.cut ? ' hatch-ambition-lane__was--cut' : ''}`}
          style={placed(outline)}
          words={outline.tip}
        />
      )}
      {range && (
        <Marked
          className={`hatch-ambition-lane__likely${range.cut ? ' hatch-ambition-lane__likely--cut' : ''}`}
          style={placed(range)}
          words={range.tip}
        />
      )}
      {end && range?.end && (
        <span className="hatch-ambition-lane__to" aria-hidden="true">
          {range.end}
        </span>
      )}
    </>
  );
}

/** Under a lane's marks: the line from where the range stood to where it is,
    and how far that is. */
export function ForecastMove({ forecast: { move } }: { forecast: LaneForecast }) {
  if (!move) return null;

  const { x1, x2, label } = move;

  return (
    <div className="hatch-ambition-lane__move" aria-hidden="true">
      <span
        className="hatch-ambition-lane__connector"
        style={placed({ x: Math.min(x1, x2), width: Math.abs(x2 - x1) })}
      />
      <Label at={(x1 + x2) / 2} words={label} />
    </div>
  );
}
