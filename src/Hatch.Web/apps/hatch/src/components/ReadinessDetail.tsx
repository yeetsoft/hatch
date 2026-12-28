import { useCallback, useState } from 'react';
import type { ReactNode } from 'react';
import { Link } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { AreaFoot } from './AreaFoot';
import { CapabilityDot } from './CapabilityDot';
import { ReadinessGoal } from './ReadinessGoal';
import { CapabilityFoot, CapabilityHereForm, MoveToLevelForm } from './ReadinessCapabilityForms';
import { getAreaEvents } from '../api/client';
import { areaEventWords, byLevelDescending, missingAbove, verdictWords } from '../lib/readinessDetail';
import type { LevelLabel, ScaleLevel } from '../lib/readinessLadder';
import { lookOf } from '../lib/readiness';
import { askability, inFlightWords, lowerGoalNote, writeWithdraw } from '../lib/readinessShapingAsk';
import { LOOK_WORDS } from '../lib/trl';
import { draftSummary, nextLevelsPath, productPagePath } from '../lib/productPage';
import { draftCounts } from '../lib/areaNextLevels';
import { scopedPath } from '../lib/scope';
import { useLoaded } from '../lib/useLoaded';
import type { ProjectEvent, ReadinessArea, ReadinessCapability, ReadinessProject } from '../types';

const HISTORY_SHOWN = 3;

/** An area's events, newest first: the last three with a control to show the rest, or every one (`all`), as the area's
    own page draws them. `above` is drawn over the list from the same events, so a chart of them asks for nothing more. */
export function History({
  area,
  now,
  offsetMinutes,
  label,
  all = false,
  above,
}: {
  area: ReadinessArea;
  now: Date;
  offsetMinutes: number;
  label: LevelLabel;
  all?: boolean;
  above?: (events: ProjectEvent[]) => ReactNode;
}) {
  /* Keyed on the area as read, not its id: each re-read of the page makes a new one, so what a write did shows here
     too. */
  const load = useCallback(() => getAreaEvents(area.id), [area]);
  const { data: events, error, reload } = useLoaded<ProjectEvent[]>(load);
  const [showAll, setShowAll] = useState(false);

  const capsById = new Map(area.capabilities.map((cap) => [cap.id, cap]));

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

  const shown = all || showAll ? events : events.slice(0, HISTORY_SHOWN);

  return (
    <>
      {above?.(events)}
      <ul className="hatch-readiness-detail__events">
        {shown.map((event) => (
          <li key={event.id}>{areaEventWords(event, capsById, offsetMinutes, now, label)}</li>
        ))}
      </ul>
      {!all && !showAll && events.length > HISTORY_SHOWN && (
        <Button className="hatch-readiness-detail__show-all" onClick={() => setShowAll(true)}>
          Show all {events.length}
        </Button>
      )}
    </>
  );
}

/** One capability in the detail: its 24px numbered dot, short name, state pill, statement, how-to-tell line,
    newest verdict and links to its ambition and the epics serving it. A person who may shape the areas also gets
    Edit, which swaps those lines for the form, and Move to level. */
function DetailCapability({
  cap,
  area,
  levels,
  scopeKeys,
  now,
  offsetMinutes,
  shape,
  paper,
}: {
  cap: ReadinessCapability;
  area: ReadinessArea;
  levels: ScaleLevel[];
  scopeKeys: string[];
  now: Date;
  /** The reader's clock, for the day of the newest verdict on paper. */
  offsetMinutes?: number;
  shape?: Shape;
  /** Drawn for paper: no press, no link and no id to scroll to, with the keys as plain text. */
  paper?: boolean;
}) {
  const look = lookOf(cap);
  const [open, setOpen] = useState<'edit' | 'move' | null>(null);
  /* The press that opened the last form, which takes focus back as it is drawn again. */
  const [last, setLast] = useState<'edit' | 'move' | null>(null);

  const start = (which: 'edit' | 'move') => {
    setOpen(which);
    setLast(which);
  };
  const close = () => setOpen(null);

  return (
    <li className="hatch-readiness-detail__cap" id={paper ? undefined : `capability-${cap.id}`}>
      <div className="hatch-readiness-detail__cap-head">
        <CapabilityDot state={look} number={cap.level} aria-hidden="true" />
        <span className="hatch-readiness-detail__cap-name">{cap.shortName}</span>
        <span className="hatch-readiness-detail__cap-pill">{LOOK_WORDS[look]}</span>
        {cap.draft && <span className="hatch-readiness-detail__cap-draft">Draft</span>}
      </div>
      {shape && open === 'edit' ? (
        <CapabilityHereForm area={area} levels={levels} capability={cap} onChanged={shape.onChanged} onClose={close} />
      ) : (
        <>
          <p className="hatch-readiness-detail__cap-statement">{cap.statement}</p>
          <p className="hatch-readiness-detail__cap-how">{cap.howToTell}</p>
          <p className="hatch-readiness-detail__cap-verdict">{verdictWords(cap.newestVerdict, now, paper ? offsetMinutes : undefined)}</p>
          {paper && (cap.ambitionKey !== null || cap.servedBy.length > 0) && (
            <p className="hatch-readiness-detail__cap-links">
              {[
                ...(cap.ambitionKey !== null ? [`Ambition ${cap.ambitionKey}`] : []),
                ...(cap.servedBy.length > 0 ? [`${cap.servedBy.length === 1 ? 'Epic' : 'Epics'} ${cap.servedBy.map((epic) => epic.key).join(', ')}`] : []),
              ].join(' · ')}
            </p>
          )}
          {!paper && (cap.ambitionKey !== null || cap.servedBy.length > 0) && (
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
          {shape &&
            (open === 'move' ? (
              <MoveToLevelForm area={area} levels={levels} capability={cap} onChanged={shape.onChanged} onClose={close} />
            ) : (
              <div className="hatch-readiness-cap-presses">
                <Button
                  className="hatch-readiness-cap-press"
                  autoFocus={last === 'edit'}
                  aria-label={`Edit: ${cap.shortName}`}
                  onClick={() => start('edit')}
                >
                  Edit
                </Button>
                <Button
                  className="hatch-readiness-cap-press"
                  autoFocus={last === 'move'}
                  aria-label={`Move to level: ${cap.shortName}`}
                  onClick={() => start('move')}
                >
                  Move to level
                </Button>
              </div>
            ))}
        </>
      )}
    </li>
  );
}

/** Where a person may shape the areas: the area's project, and what reads the page again after a write. */
export interface Shape {
  project: ReadinessProject;
  onChanged: () => Promise<void> | void;
}

/** Where the area's next levels stand. An ask on its way says so to any reader, with Withdraw for a waiting one where
    the person may shape the areas. Drafts a session wrote say how many and at which levels, and lead to the page that
    reads them; with none, and none on its way, the person who may shape the areas gets the way to ask for them. An area
    with nothing to say draws nothing. */
export function NextLevelsPart({
  area,
  label,
  scopeKeys,
  shape,
}: {
  area: ReadinessArea;
  label: LevelLabel;
  scopeKeys: string[];
  shape?: Shape;
}) {
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<string | null>(null);
  /* Set by a withdrawal, so the press drawn in Withdraw's place takes the focus it had. */
  const [withdrawn, setWithdrawn] = useState(false);

  const inFlight = area.shaping ? inFlightWords(area.shaping) : null;
  const drafts = draftSummary(draftCounts(area), label);
  const press = drafts === null && shape !== undefined && askability(area, label).kind === 'askable';
  if (inFlight === null && drafts === null && !press) return null;

  const note = lowerGoalNote(area, label);

  async function withdraw() {
    if (!shape || busy) return;
    setBusy(true);
    setRefusal(null);
    const refused = await writeWithdraw(area.id);
    if (refused !== null) setRefusal(refused);
    else {
      setWithdrawn(true);
      await shape.onChanged();
    }
    setBusy(false);
  }

  return (
    <div className="hatch-readiness-next">
      <h3 className="hatch-readiness-detail__heading">Next levels</h3>
      {inFlight && (
        <p>
          {inFlight.issueKey && (
            <>
              <Link className="hatch-readiness-next__key" to={scopedPath(`/issues/${inFlight.issueKey}`, scopeKeys)}>
                {inFlight.issueKey}
              </Link>{' '}
            </>
          )}
          {inFlight.words}
        </p>
      )}
      {drafts && (
        <p>
          <Link className="hatch-readiness-link" to={nextLevelsPath(area.id, scopeKeys)}>
            {drafts}
          </Link>
        </p>
      )}
      {note && <p className="text-muted">{note}</p>}
      {shape && area.shaping?.state === 'waiting' && (
        <Button
          className="hatch-readiness-cap-press"
          aria-label={`Withdraw: ${area.name}`}
          aria-disabled={busy || undefined}
          onClick={() => void withdraw()}
        >
          Withdraw
        </Button>
      )}
      {press && (
        <Link
          className="hatch-readiness-link"
          aria-label={`Shape the next levels: ${area.name}`}
          to={nextLevelsPath(area.id, scopeKeys)}
          ref={(link) => {
            if (withdrawn) link?.focus();
          }}
        >
          Shape the next levels
        </Link>
      )}
      {refusal && (
        <p className="text-danger" role="alert">
          {refusal}
        </p>
      )}
    </div>
  );
}

/** An area's capabilities, grouped by level, highest first, under each level's number and name. On screen it is the
    detail's right column, with its heading, the line saying what is missing and the presses a person who may shape the
    areas gets. On paper (`paper`) it is the groups alone: the page above heads it, and nothing in it is a control, a
    link or a shape; the keys are text and each verdict's day is the reader's. */
export function ReadinessCapabilities({
  area,
  levels,
  scopeKeys = [],
  now,
  offsetMinutes,
  shape,
  paper = false,
}: {
  area: ReadinessArea;
  levels: ScaleLevel[];
  scopeKeys?: string[];
  now: Date;
  /** The reader's clock, minutes east of UTC. */
  offsetMinutes?: number;
  shape?: Shape;
  paper?: boolean;
}) {
  const groups = byLevelDescending(area, levels);
  const missing = paper ? null : missingAbove(area);

  const body =
    area.capabilities.length === 0 ? (
      <p className="text-muted">{shape && !paper ? 'Nothing is written yet. Add a capability at the level it proves.' : 'Nothing is written on it.'}</p>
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
                <DetailCapability
                  key={cap.id}
                  cap={cap}
                  area={area}
                  levels={levels}
                  scopeKeys={scopeKeys}
                  now={now}
                  offsetMinutes={offsetMinutes}
                  shape={paper ? undefined : shape}
                  paper={paper}
                />
              ))}
            </ul>
          </div>
        ))}
      </>
    );

  if (paper) return <div className="hatch-readiness-capabilities hatch-readiness-capabilities--paper">{body}</div>;

  return (
    <div className="hatch-readiness-detail__capabilities">
      <h3 className="hatch-readiness-detail__heading">Capabilities</h3>
      {body}
      {shape && <CapabilityFoot area={area} levels={levels} onChanged={shape.onChanged} />}
    </div>
  );
}

/** What an open area shows under its row: what last happened to it, and every capability behind its level, grouped
    by level, highest first. A heading, which has no capability of its own, says so instead of the capabilities;
    its history reads the same as any other area's. */
export function ReadinessDetail({
  area,
  levels,
  label = 'TRL',
  scopeKeys,
  now,
  offsetMinutes,
  id,
  shape,
}: {
  area: ReadinessArea;
  levels: ScaleLevel[];
  /** What a level is called: *Level* where the project has a ladder. */
  label?: LevelLabel;
  scopeKeys: string[];
  /** The reader's clock, for how long ago a capability's newest verdict landed. */
  now: Date;
  /** The reader's clock, minutes east of UTC, for the day a level changed. */
  offsetMinutes: number;
  id: string;
  /** Left off, the detail draws no press: neither a capability's, nor the two that add one, nor This area. */
  shape?: Shape;
}) {
  return (
    <div className="hatch-readiness-detail" id={id}>
      <p className="hatch-readiness-detail__open">
        <Link className="hatch-readiness-link" to={productPagePath(area.id, scopeKeys)}>
          Open its page
        </Link>
      </p>
      <div className="hatch-readiness-detail__left">
        {area.level !== null && (
          <ReadinessGoal area={area} levels={levels} label={label} scopeKeys={scopeKeys} now={now} onChanged={shape?.onChanged} projectKey={shape?.project.key} />
        )}
        {area.level !== null && <NextLevelsPart area={area} label={label} scopeKeys={scopeKeys} shape={shape} />}
        <div className="hatch-readiness-detail__history">
          <h3 className="hatch-readiness-detail__heading">History</h3>
          <History area={area} now={now} offsetMinutes={offsetMinutes} label={label} />
        </div>
      </div>
      <ReadinessCapabilities area={area} levels={levels} scopeKeys={scopeKeys} now={now} offsetMinutes={offsetMinutes} shape={shape} />
      {shape && <AreaFoot area={area} project={shape.project} onChanged={shape.onChanged} />}
    </div>
  );
}
