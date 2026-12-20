import { useId } from 'react';
import { batteryLabel, percentLabel, ringFraction, rowPercent, sessionLimit, usageVars, worstRow } from '../lib/utilization';
import type { Utilization } from '../types';

/** The ring's geometry, in the SVG's own units. A 24-unit box with a stroke
    outside a disc, so the two readings never overlap. */
const SIZE = 24;
const CENTRE = SIZE / 2;
const RING_RADIUS = 9.5;
const DISC_RADIUS = 6.5;
const RING_CIRCUMFERENCE = 2 * Math.PI * RING_RADIUS;

/**
 * The glyph alone: the disc and the ring, with no button around it, so the
 * bar's battery and the gear's usage row draw the same picture and neither
 * nests a button in a button. It paints in `currentColor`, so the caller's
 * `--usage-ink` is its ink.
 *
 * The fill is the percentage - a disc clipped from the bottom, so it reads the
 * way a battery does. The ring around it is the window still to run, drawn as
 * an arc from the top. They are deliberately different shapes: they are
 * different quantities, and a second arc would read as more of the first.
 *
 * A window with no reset instant draws the ring as a dashed track rather than
 * as a full or an empty one. "We do not know when this comes back" and "it
 * comes back now" are not the same thing and must not look the same.
 */
export function BatteryGlyph({ reading, now }: { reading: Utilization | null; now: Date }) {
  // A document-unique id, because the clip path is referenced by url() and two
  // batteries on one page sharing one id would clip through each other.
  const clipId = useId();

  const limit = sessionLimit(reading);
  const fraction = ringFraction(limit?.resetsAt, now);

  // The share of the disc that is ink. No session row at all draws an empty
  // disc under an em dash rather than a made-up level.
  const filled = limit === null ? 0 : Math.min(100, Math.max(0, rowPercent(limit, now))) / 100;

  return (
    <svg className="hatch-battery-glyph" viewBox={`0 0 ${SIZE} ${SIZE}`} aria-hidden="true" focusable="false">
      <defs>
        <clipPath id={clipId}>
          <circle cx={CENTRE} cy={CENTRE} r={DISC_RADIUS} />
        </clipPath>
      </defs>

      {/* The track the arc is drawn on, so a nearly-spent window is still a
          circle rather than a lone stub floating on the bar. */}
      <circle className="hatch-battery-track" cx={CENTRE} cy={CENTRE} r={RING_RADIUS} />

      {fraction === null ? (
        <circle
          className="hatch-battery-ring hatch-battery-ring-unknown"
          cx={CENTRE}
          cy={CENTRE}
          r={RING_RADIUS}
        />
      ) : (
        <circle
          className="hatch-battery-ring"
          cx={CENTRE}
          cy={CENTRE}
          r={RING_RADIUS}
          /* Started at twelve o'clock and run clockwise, which is how every
             timer anybody has used runs. */
          transform={`rotate(-90 ${CENTRE} ${CENTRE})`}
          strokeDasharray={RING_CIRCUMFERENCE}
          strokeDashoffset={RING_CIRCUMFERENCE * (1 - fraction)}
        />
      )}

      <circle className="hatch-battery-disc" cx={CENTRE} cy={CENTRE} r={DISC_RADIUS} />
      {/* Clipped from the bottom by a rect rather than by an arc: a chord
          through a circle is a fiddly path, and a rect over the top of the
          disc is the same picture with none of the trigonometry. */}
      <rect
        className="hatch-battery-fill"
        x={CENTRE - DISC_RADIUS}
        y={CENTRE + DISC_RADIUS - 2 * DISC_RADIUS * filled}
        width={2 * DISC_RADIUS}
        height={2 * DISC_RADIUS * filled}
        clipPath={`url(#${clipId})`}
      />
    </svg>
  );
}

/**
 * Two numbers in one glyph: how much of the session window has been spent, and
 * how much of the five hours is left before it comes back. The picture is
 * {@link BatteryGlyph}'s.
 *
 * Returns null when there is no battery - no runner of mine has reported a
 * reading. No element, no placeholder, no reserved space.
 */
export function UtilizationBattery({
  reading,
  now,
  onOpen,
  compact = false,
}: {
  reading: Utilization | null;
  now: Date;
  onOpen: () => void;
  /** The small form: the glyph alone on its colour, with no figure. The name
      and tooltip are the same either way. */
  compact?: boolean;
}) {
  const limit = sessionLimit(reading);
  const label = batteryLabel(reading, now);

  // The colour is the worst window's, not the session's own - the battery
  // says the worst news in the account without being opened.
  const worst = worstRow(reading, now);

  if (reading === null) return null;

  return (
    <button
      type="button"
      className={compact ? 'hatch-battery hatch-battery-compact' : 'hatch-battery'}
      style={usageVars(worst ? rowPercent(worst, now) : 0)}
      onClick={onOpen}
      title={label}
      aria-label={label}
      aria-haspopup="dialog"
    >
      <BatteryGlyph reading={reading} now={now} />

      {!compact && <span className="hatch-battery-percent">{percentLabel(limit, now)}</span>}
    </button>
  );
}
