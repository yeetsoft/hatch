import { Link } from 'react-router-dom';
import { SegmentedControl } from '@hatch/ui';
import {
  EVERY_CHOICES,
  WEEKDAYS,
  nextPostLine,
  weekdayLabel,
  type RowFields,
  type Weekday,
} from '../lib/reportSchedule';
import { useNextPost } from '../lib/useNextPost';

const WRITTEN_FOR = [
  { value: 'client' as const, label: 'Client' },
  { value: 'team' as const, label: 'Team' },
];

/** The fields of a schedule's day and time: how often, on which day, at what time, and who it is written for. */
export type WhenFields = Pick<RowFields, 'every' | 'weekday' | 'at' | 'written'>;

/**
 * Every, On, At and Written for, each named for its room. The progress report's fields and the readiness schedule's
 * both draw it, so a room's two schedules are set the same way. `onChange` is given the fields that changed.
 */
export function ScheduleWhenRow({
  room,
  value,
  onChange: set,
}: {
  /** The room's name as a person reads it: "#spotlite-updates". */
  room: string;
  value: WhenFields;
  onChange: (change: Partial<WhenFields>) => void;
}) {
  return (
    <div className="hatch-report-schedule-fields__row">
      <label className="hatch-report-schedule-field">
        <span className="hatch-report-schedule-field__label">Every</span>
        <select
          aria-label={`Every, ${room}`}
          value={value.every}
          onChange={(event) => set({ every: Number(event.target.value) })}
        >
          {EVERY_CHOICES.map((weeks) => (
            <option key={weeks} value={weeks}>
              {weeks === 1 ? 'week' : `${weeks} weeks`}
            </option>
          ))}
        </select>
      </label>

      <label className="hatch-report-schedule-field">
        <span className="hatch-report-schedule-field__label">On</span>
        <select
          aria-label={`On, ${room}`}
          value={value.weekday}
          onChange={(event) => set({ weekday: event.target.value as Weekday })}
        >
          {WEEKDAYS.map((day) => (
            <option key={day} value={day}>
              {weekdayLabel(day)}
            </option>
          ))}
        </select>
      </label>

      <label className="hatch-report-schedule-field">
        <span className="hatch-report-schedule-field__label">At</span>
        <input
          type="time"
          aria-label={`At, ${room}`}
          value={value.at}
          onChange={(event) => set({ at: event.target.value })}
        />
      </label>

      <div className="hatch-report-schedule-field">
        <span className="hatch-report-schedule-field__label" aria-hidden="true">
          Written for
        </span>
        <SegmentedControl
          label={`Written for, ${room}`}
          options={WRITTEN_FOR}
          value={value.written}
          onSelect={(written) => set({ written })}
        />
      </div>
    </div>
  );
}

/**
 * The tick for the PDF and what it needs, named for its room. The progress report's fields and the readiness schedule's
 * both draw it, under Written for. `onChange` is given the field that changed.
 */
export function ScheduleAttachRow({
  room,
  value,
  onChange: set,
}: {
  /** The room's name as a person reads it: "#spotlite-updates". */
  room: string;
  value: Pick<RowFields, 'attachPdf'>;
  onChange: (change: Pick<RowFields, 'attachPdf'>) => void;
}) {
  return (
    <div className="hatch-report-schedule-attach">
      <label className="hatch-report-schedule-attach__tick">
        <input
          type="checkbox"
          aria-label={`Attach the PDF, ${room}`}
          checked={value.attachPdf}
          onChange={(event) => set({ attachPdf: event.target.checked })}
        />
        <span>Attach the PDF, for people in the room who cannot sign in to Hatch</span>
      </label>
      <p className="hatch-report-schedule-attach__note text-muted">
        Needs the <code>files:write</code> permission on the Slack app.{' '}
        <Link to="/docs/hatch-in-slack#the-pdf">About the PDF</Link>
      </p>
    </div>
  );
}

/**
 * One room's schedule: Every, On, At and Written for, the tick for the PDF, and under them the "Next post" line. Every
 * control is named for its room, so a screen reader says which room's time it is on. It is the
 * component the report's dialog draws for each ticked room, and the one a room's own card opens.
 *
 * The line is the server's own reckoning (`useNextPost`); this draws no date arithmetic.
 */
export function ReportScheduleFields({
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
  value: RowFields;
  onChange: (next: RowFields) => void;
  /** The reader's own time zone, which the times are in and the read is made in. */
  zone: string;
  now: Date;
}) {
  const next = useNextPost(roomId, value, zone);
  const set = (change: Partial<RowFields>) => onChange({ ...value, ...change });

  return (
    <div className="hatch-report-schedule-fields">
      <ScheduleWhenRow room={room} value={value} onChange={set} />

      <ScheduleAttachRow room={room} value={value} onChange={set} />

      {/* Announced when it changes: the read lands after the field that asked for it. */}
      <p className="hatch-report-schedule-fields__next text-muted" role="status" aria-live="polite">
        {nextPostLine(next, zone, now)}
      </p>
    </div>
  );
}
