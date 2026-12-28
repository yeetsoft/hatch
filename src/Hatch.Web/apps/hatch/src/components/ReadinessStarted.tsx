import { Link } from 'react-router-dom';
import { areaPath, callWords, pitchPath } from '../lib/pitches';
import { dayOfInstant } from '../lib/readinessSince';
import type { ReadinessStartedPitch } from '../types';

/** The pitches a key started on a project's agent allowance in the last seven days, newest first, under its
    proposals. A row links to its pitch, and to the area it was filed as while there is one. Nothing where none was
    started. */
export function ReadinessStarted({ starts, now, offsetMinutes }: { starts: ReadinessStartedPitch[]; now: Date; offsetMinutes: number }) {
  if (starts.length === 0) return null;

  return (
    <div className="hatch-readiness-started">
      <h3 className="hatch-readiness-started__head">Started by agents</h3>
      <ul className="hatch-readiness-started__rows">
        {starts.map((s) => (
          <li key={`${s.pitchId}-${s.at}`} className="hatch-readiness-started__row">
            {/* The title, the key and the reason are somebody else's text: text children, never markdown. */}
            <Link className="hatch-readiness-started__title hatch-readiness-link" to={pitchPath(s.pitchId)}>
              {s.title}
            </Link>
            <span className="hatch-readiness-started__about">
              <span>
                {s.key} {callWords(s.call)}
              </span>
              <span>{dayOfInstant(s.at, now, offsetMinutes)}</span>
              {s.areaId != null && (
                <Link className="hatch-readiness-started__area hatch-readiness-link" to={areaPath(s.areaId)}>
                  {s.areaName}
                </Link>
              )}
            </span>
            {s.reason && <p className="hatch-readiness-started__reason">{s.reason}</p>}
          </li>
        ))}
      </ul>
    </div>
  );
}
