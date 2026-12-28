import { nothingTicked, leaveOutAfterTick, nextReadinessLine, tickedIn, TICK_ONE, type ReadinessFields } from '../lib/readinessSchedule';
import { useReadinessNextPost } from '../lib/useReadinessNextPost';
import type { ReadinessProject } from '../types';
import { ReadinessAreaTicks } from './ReadinessAreaTicks';
import { ScheduleAttachRow, ScheduleWhenRow } from './ReportScheduleFields';

/**
 * One room's readiness schedule: Every, On, At and Written for, the tick for the PDF, the areas of each project the room
 * carries, and under them the "Next post" line. Every control is named for its room, so a screen reader says which
 * room's it is on. The areas are ticked by the rules the Download PDF dialog follows. The Readiness page's dialog draws it too.
 *
 * The line is the server's own reckoning (`useReadinessNextPost`); this draws no date arithmetic.
 */
export function ReadinessScheduleFields({
  roomId,
  room,
  value,
  projects,
  onChange,
  zone,
  now,
}: {
  roomId: number;
  /** The room's name as a person reads it: "#spotlite-updates". */
  room: string;
  value: ReadinessFields;
  /** The projects the room carries, with their areas. */
  projects: readonly ReadinessProject[];
  onChange: (next: ReadinessFields) => void;
  /** The reader's own time zone, which the times are in and the read is made in. */
  zone: string;
  now: Date;
}) {
  const next = useReadinessNextPost(roomId, value, zone);

  return (
    <div className="hatch-report-schedule-fields hatch-readiness-schedule-fields">
      <ScheduleWhenRow room={room} value={value} onChange={(change) => onChange({ ...value, ...change })} />

      <ScheduleAttachRow room={room} value={value} onChange={(change) => onChange({ ...value, ...change })} />

      <div role="group" aria-label={`Areas, ${room}`} className="hatch-readiness-schedule-fields__areas">
        {projects.map((project) => (
          <ReadinessAreaTicks
            key={project.id}
            project={project}
            ticked={tickedIn(project, value.leaveOut)}
            legend={`Areas in ${project.name}`}
            onTick={(id, on) => onChange({ ...value, leaveOut: leaveOutAfterTick(project, value.leaveOut, id, on) })}
          />
        ))}
        {nothingTicked(projects, value.leaveOut) && (
          <p className="text-danger" role="alert">
            {TICK_ONE}
          </p>
        )}
      </div>

      {/* Announced when it changes: the read lands after the field that asked for it. */}
      <p className="hatch-report-schedule-fields__next text-muted" role="status" aria-live="polite">
        {nextReadinessLine(next, zone, now)}
      </p>
    </div>
  );
}
