import { useCallback, useState } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { AreaFoot } from './AreaFoot';
import { CapabilityDot } from './CapabilityDot';
import { getAreaEvents } from '../api/client';
import { areaEventWords, byLevelDescending, missingAbove, verdictWords } from '../lib/readinessDetail';
import { lookOf } from '../lib/readiness';
import { LOOK_WORDS } from '../lib/trl';
import { scopedPath } from '../lib/scope';
import { useLoaded } from '../lib/useLoaded';
import type { ProjectEvent, ReadinessArea, ReadinessCapability, ReadinessLevel, ReadinessProject } from '../types';

const HISTORY_SHOWN = 3;

/** The last three of an area's events, with a control to show the rest - no page lists an area's events on its
    own, so this is where the link the brief asks for opens. */
function History({
  areaId,
  caps,
  now,
  offsetMinutes,
}: {
  areaId: number;
  caps: readonly ReadinessCapability[];
  now: Date;
  offsetMinutes: number;
}) {
  const load = useCallback(() => getAreaEvents(areaId), [areaId]);
  const { data: events, error, reload } = useLoaded<ProjectEvent[]>(load);
  const [showAll, setShowAll] = useState(false);

  const capsById = new Map(caps.map((cap) => [cap.id, cap]));

  if (error !== null) {
    return (
      <div role="alert">
        <p className="text-danger">History could not be read: {error}</p>
        <Button onClick={reload}>Try again</Button>
      </div>
    );
  }

  if (events === null) return <p className="text-muted">Loading…</p>;
  if (events.length === 0) return <p className="text-muted">Nothing has happened to it yet.</p>;

  const shown = showAll ? events : events.slice(0, HISTORY_SHOWN);

  return (
    <>
      <ul className="hatch-readiness-detail__events">
        {shown.map((event) => (
          <li key={event.id}>{areaEventWords(event, capsById, offsetMinutes, now)}</li>
        ))}
      </ul>
      {!showAll && events.length > HISTORY_SHOWN && (
        <Button className="hatch-readiness-detail__show-all" onClick={() => setShowAll(true)}>
          Show all {events.length}
        </Button>
      )}
    </>
  );
}

/** One capability in the detail: its 24px numbered dot, short name, state pill, statement, how-to-tell line,
    newest verdict and links to its ambition and the epics serving it. */
function DetailCapability({ cap, scopeKeys, now }: { cap: ReadinessArea['capabilities'][number]; scopeKeys: string[]; now: Date }) {
  const look = lookOf(cap);

  return (
    <li className="hatch-readiness-detail__cap" id={`capability-${cap.id}`}>
      <div className="hatch-readiness-detail__cap-head">
        <CapabilityDot state={look} number={cap.level} aria-hidden="true" />
        <span className="hatch-readiness-detail__cap-name">{cap.shortName}</span>
        <span className="hatch-readiness-detail__cap-pill">{LOOK_WORDS[look]}</span>
      </div>
      <p className="hatch-readiness-detail__cap-statement">{cap.statement}</p>
      <p className="hatch-readiness-detail__cap-how">{cap.howToTell}</p>
      <p className="hatch-readiness-detail__cap-verdict">{verdictWords(cap.newestVerdict, now)}</p>
      {(cap.ambitionKey !== null || cap.servedBy.length > 0) && (
        <p className="hatch-readiness-detail__cap-links">
          {cap.ambitionKey !== null && (
            <Link to={scopedPath(`/issues/${cap.ambitionKey}`, scopeKeys)}>{cap.ambitionTitle ?? cap.ambitionKey}</Link>
          )}
          {cap.servedBy.map((epic) => (
            <Link key={epic.key} to={scopedPath(`/issues/${epic.key}`, scopeKeys)}>
              {epic.title}
            </Link>
          ))}
        </p>
      )}
    </li>
  );
}

/** What an open area shows under its row: what last happened to it, and every capability behind its level, grouped
    by level, highest first. A heading, which has no capability of its own, says so instead of the capabilities;
    its history reads the same as any other area's. */
export function ReadinessDetail({
  area,
  levels,
  scopeKeys,
  now,
  offsetMinutes,
  id,
  shape,
}: {
  area: ReadinessArea;
  levels: ReadinessLevel[];
  scopeKeys: string[];
  /** The reader's clock, for how long ago a capability's newest verdict landed. */
  now: Date;
  /** The reader's clock, minutes east of UTC, for the day a level changed. */
  offsetMinutes: number;
  id: string;
  /** Where a person may shape the areas: the area's project, and what reads the page again after a write. Left off,
      the detail draws no This area line. */
  shape?: { project: ReadinessProject; onChanged: () => Promise<void> | void };
}) {
  const groups = byLevelDescending(area, levels);
  const missing = missingAbove(area);

  return (
    <div className="hatch-readiness-detail" id={id}>
      <div className="hatch-readiness-detail__history">
        <h3 className="hatch-readiness-detail__heading">History</h3>
        <History areaId={area.id} caps={area.capabilities} now={now} offsetMinutes={offsetMinutes} />
      </div>
      <div className="hatch-readiness-detail__capabilities">
        <h3 className="hatch-readiness-detail__heading">Capabilities</h3>
        {area.capabilities.length === 0 ? (
          <p className="text-muted">Nothing is written on it.</p>
        ) : (
          <>
            {missing !== null && <p className="hatch-readiness-detail__missing">{missing}</p>}
            {groups.map((group) => (
              <div key={group.level} className="hatch-readiness-detail__level">
                <h4 className="hatch-readiness-detail__level-heading">
                  {group.level} {group.name}
                </h4>
                <ul className="hatch-readiness-detail__caps">
                  {group.caps.map((cap) => (
                    <DetailCapability key={cap.id} cap={cap} scopeKeys={scopeKeys} now={now} />
                  ))}
                </ul>
              </div>
            ))}
          </>
        )}
      </div>
      {shape && <AreaFoot area={area} project={shape.project} onChanged={shape.onChanged} />}
    </div>
  );
}
