import { FLOW_EVERY_CHOICES, nextFlowLine, type FlowFields } from '../lib/flowSchedule';
import { useFlowNextPost } from '../lib/useFlowNextPost';

/**
 * One room's flow schedule: How often and From, and under them the "Next post" line. Every control is
 * named for its room, so a screen reader says which room's time it is on.
 *
 * The line is the server's own reckoning (`useFlowNextPost`); this draws no date arithmetic.
 */
export function FlowScheduleFields({
  roomId,
  room,
  value,
  onChange,
  zone,
  now,
}: {
  roomId: number;
  /** The room's name as a person reads it: "#spotlite-updates". */
  room: string;
  value: FlowFields;
  onChange: (next: FlowFields) => void;
  /** The reader's own time zone, which the times are in and the read is made in. */
  zone: string;
  now: Date;
}) {
  const next = useFlowNextPost(roomId, value, zone);
  const set = (change: Partial<FlowFields>) => onChange({ ...value, ...change });

  return (
    <div className="hatch-report-schedule-fields hatch-flow-schedule-fields">
      <div className="hatch-report-schedule-fields__row">
        <label className="hatch-report-schedule-field">
          <span className="hatch-report-schedule-field__label">How often</span>
          <select
            aria-label={`How often, ${room}`}
            value={value.everyHours}
            onChange={(event) => set({ everyHours: Number(event.target.value) })}
          >
            {FLOW_EVERY_CHOICES.map((hours) => (
              <option key={hours} value={hours}>
                {hours === 1 ? 'hour' : `${hours} hours`}
              </option>
            ))}
          </select>
        </label>

        <label className="hatch-report-schedule-field">
          <span className="hatch-report-schedule-field__label">From</span>
          <input
            type="time"
            aria-label={`From, ${room}`}
            value={value.from}
            onChange={(event) => set({ from: event.target.value })}
          />
        </label>
      </div>

      {/* Announced when it changes: the read lands after the field that asked for it. */}
      <p className="hatch-report-schedule-fields__next text-muted" role="status" aria-live="polite">
        {nextFlowLine(next, zone, now)}
      </p>
    </div>
  );
}
