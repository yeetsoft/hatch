import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { Button, EmptyState, PageHeader } from '@hatch/ui';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import { getReadiness, putReadinessVisit } from '../api/client';
import { AmbitionViewSwitch } from '../components/AmbitionViewSwitch';
import { AddAreaButton } from '../components/AreaDialogs';
import { ReadinessDownloadButton } from '../components/ReadinessDownload';
import { ReadinessChart } from '../components/ReadinessChart';
import { ReadinessPaceDialog } from '../components/ReadinessPaceDialog';
import { ReadinessScheduleButton } from '../components/ReadinessScheduleDialog';
import { ReadinessScale } from '../components/ReadinessScale';
import { ReadinessSince } from '../components/ReadinessSince';
import { ReadinessSteer } from '../components/ReadinessSteer';
import { ShapeNextLevelsDialog } from '../components/ShapeNextLevelsDialog';
import { ScopeGate } from '../components/ScopeGate';
import { TrlDot } from '../components/TrlDot';
import { FIRST_VISIT_NOTE } from '../lib/ambitionChanges';
import { dayOf } from '../lib/ambitionLanes';
import { holdFirstRead, shouldRecord, shownBasis } from '../lib/ambitionVisit';
import type { HeldVisit } from '../lib/ambitionVisit';
import { areasOf, inScope, leadParts, levelCounts } from '../lib/readiness';
import { labelOf } from '../lib/readinessLadder';
import type { LevelLabel } from '../lib/readinessLadder';
import { mayShape } from '../lib/readinessShaping';
import { canSetSchedule } from '../lib/reportSchedule';
import { areaInAddress, paceInAddress, withoutPace } from '../lib/readinessDetail';
import { sinceFor, sinceHead, sinceInAddress, sincePressLabel, withoutSince } from '../lib/readinessSince';
import { readinessMode, withReadinessMode } from '../lib/readinessSteer';
import type { ReadinessMode } from '../lib/readinessSteer';
import { scopeSearch } from '../lib/scope';
import type { SinceChoice } from '../lib/readinessSince';
import { LOOKS, LOOK_WORDS } from '../lib/trl';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import { usePrintLight } from '../lib/usePrintLight';
import { useScope } from '../lib/useScope';
import type { ChangeBasis, Project, ReadinessArea, ReadinessRead } from '../types';

/** What the page draws: the read, narrowed to the projects in scope, and the scope it was made for. */
export interface ReadinessView {
  read: ReadinessRead;
  /** The basis to draw, which over a later read is the first one's: see lib/ambitionVisit. */
  basis: ChangeBasis;
  /** The scope this was fetched under, so a read made before the provider's list landed is never drawn. */
  scopeKey: string;
}

/**
 * Every area of the projects in scope, two ways. Steer, which the page opens on, is one row for each. Report is one
 * chart on the Technology Readiness Level (TRL) scale, with what stops each area. The address says which.
 *
 * The chart's server read takes one project or none, so one project in scope is asked for by itself, and more are read
 * together and narrowed here.
 */
export function ReadinessPage() {
  return (
    <ScopeGate>
      <ReadinessModes />
    </ScopeGate>
  );
}

/* Two components rather than a branch inside one, so Steer makes none of the chart's read and never records a visit. A
   change of side is a new history entry, so Back returns to the side before; a press that only tidies the address
   replaces the entry, and one that changes nothing does nothing. */
function ReadinessModes() {
  const [params] = useSearchParams();
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const mode = readinessMode(params);
  /* Held here, so neither clearing the list nor a change of side brings the opening view back in this visit. */
  const [opened, setOpened] = useState(false);
  const onOpened = useCallback(() => setOpened(true), []);

  const onView = (next: ReadinessMode) => {
    const search = scopeSearch(withReadinessMode(params, next));
    if (search === scopeSearch(params)) return;
    navigate({ pathname, search }, { replace: next === mode });
  };

  return mode === 'report' ? (
    <ReadinessContent onView={onView} />
  ) : (
    <ReadinessSteer onView={onView} opened={opened} onOpened={onOpened} />
  );
}

function ReadinessContent({ onView }: { onView: (mode: ReadinessMode) => void }) {
  usePrintLight();
  const scope = useScope();
  const { me } = useMe();
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';
  const [params] = useSearchParams();
  const { pathname, hash } = useLocation();
  const navigate = useNavigate();
  const [picked, setPicked] = useState<SinceChoice>({ kind: 'visit' });
  /* A valid `since` in the address wins over what was picked, and nothing is copied into state, so a link followed
     while the page is open takes effect too. Keyed on the address's own text: `params` is a new object every render. */
  const search = params.toString();
  const fromAddress = useMemo(() => sinceInAddress(new URLSearchParams(search)), [search]);
  const choice = fromAddress ?? picked;
  /* What the first drawn read ran from, and whether this mount has recorded its
     visit: see lib/ambitionVisit. */
  const heldRef = useRef<HeldVisit | null>(null);
  const recordedRef = useRef(false);

  const load = useCallback(async (): Promise<ReadinessView | null> => {
    /* No read before the provider's project list has landed: one made then would still be on its way, asking from no
       instant, as the visit is recorded - and would come back saying nothing has moved since a moment ago. */
    if (!scope.loaded) return null;
    const now = new Date();
    const read = await getReadiness(
      scope.isScoped && scope.ids.length === 1 ? scope.ids[0] : undefined,
      sinceFor(choice, heldRef.current, now, -now.getTimezoneOffset()),
    );
    return {
      read: { ...read, projects: inScope(read.projects, scope.isScoped ? scope.ids : []) },
      basis: choice.kind === 'visit' ? shownBasis(heldRef.current, read) : 'given',
      scopeKey,
    };
  }, [scope.loaded, scope.isScoped, scope.ids, scopeKey, choice]);

  const { data, error, reload } = useLoaded<ReadinessView | null>(load);

  /* Only a read made for the scope now in force is drawn. */
  const current = data !== null && scope.loaded && data.scopeKey === scopeKey;

  /* Opening the page is looking at it, so the visit is recorded once a read has
     been drawn. A write that fails changes nothing on screen: the next visit
     reads from the earlier one. */
  useEffect(() => {
    const read = data?.read ?? null;
    if (!read || !shouldRecord({ current, changes: read, recorded: recordedRef.current })) return;
    recordedRef.current = true;
    heldRef.current = holdFirstRead(heldRef.current, read);
    putReadinessVisit().catch(() => {});
  }, [current, data]);

  /* Takes a part out of the address. It says `view=report` as it goes, since that part may be all that held the
     chart open. The entry is replaced, so Back is not a trap. `scopeSearch` writes the scope's commas as they were,
     which `setSearchParams` would not. */
  const rewrite = (next: URLSearchParams) =>
    navigate({ pathname, search: scopeSearch(withReadinessMode(next, 'report')), hash }, { replace: true });

  /* Picking a choice takes `since` out of the address, so a copied address opens the page as it is seen. */
  const onChoose = (next: SinceChoice) => {
    setPicked(next);
    if (fromAddress !== null) rewrite(withoutSince(params));
  };

  if (error && !data) return <ReadinessFailed error={error} onRetry={reload} onView={onView} />;
  if (!data || !current) return <p className="text-muted">Loading…</p>;

  return (
    <ReadinessBody
      read={data.read}
      marks={scope.allProjects}
      now={new Date()}
      offsetMinutes={-new Date().getTimezoneOffset()}
      scopeKeys={scope.isScoped ? scope.keys : []}
      canShape={mayShape(me)}
      post={canSetSchedule(me) ? { projects: scope.projects, isScoped: scope.isScoped } : undefined}
      onChanged={reload}
      since={{ choice, basis: data.basis, onChoose }}
      openArea={areaInAddress(params)}
      openPace={paceInAddress(params)}
      onPaceClosed={() => rewrite(withoutPace(params))}
      onView={onView}
    />
  );
}

/** What stays where the read fails: the header, what failed and a way to ask again. */
export function ReadinessFailed({
  error,
  onRetry,
  onView,
}: {
  error: string;
  onRetry: () => void;
  onView?: (mode: ReadinessMode) => void;
}) {
  return (
    <div className="hatch-page">
      <ReadinessHeader onView={onView} />
      <div className="hatch-readiness-failed" role="alert">
        <p className="text-danger">Readiness could not be read: {error}</p>
        <Button onClick={onRetry}>Try again</Button>
      </div>
    </div>
  );
}

/** The report's heading: the title, the switch beside it and a line ending in the link that opens the scale. */
export function ReadinessHeader({
  actions,
  laddered = false,
  onView,
}: {
  actions?: ReactNode;
  /** One project is shown and it has a ladder. */
  laddered?: boolean;
  /** Changes the side; left off, no switch is drawn. */
  onView?: (mode: ReadinessMode) => void;
} = {}) {
  return (
    <PageHeader
      title="Readiness"
      switcher={onView && <AmbitionViewSwitch mode="report" onView={onView} />}
      description={
        <>
          {laddered
            ? 'Where each area of the product stands on this project\u2019s nine levels, read from the capabilities that hold.'
            : 'Where each area of the product stands on the nine-level Technology Readiness scale, read from the capabilities that hold.'}{' '}
          <a href="#about-trl" className="hatch-readiness-link" onClick={openScale}>
            {laddered ? 'How the levels work' : 'How TRL works'}
          </a>
        </>
      }
      actions={actions}
    />
  );
}

/** The link opens the scale as it scrolls to it: a bare fragment does not open a closed `<details>`. */
function openScale() {
  const scale = document.getElementById('about-trl');
  if (scale instanceof HTMLDetailsElement) scale.open = true;
}

/** The legend: each look of a dot, in its own words. */
export function ReadinessLegend() {
  return (
    <ul className="hatch-readiness-legend" aria-label="What a dot means">
      {LOOKS.map((look) => (
        <li key={look} className="hatch-readiness-legend__item">
          <TrlDot look={look} />
          {LOOK_WORDS[look]}
        </li>
      ))}
      <li className="hatch-readiness-legend__item">
        <span className="hatch-readiness-legend__gap" aria-hidden="true" />
        The gap to a goal
      </li>
    </ul>
  );
}

/** The lead line under the title: the areas counted, the median, the goals, what moved and when the read was made. On
    paper (`onPaper`) its last part names the day it was read, never *today*. */
export function ReadinessLead({
  areas,
  readAt,
  now,
  offsetMinutes,
  since,
  onPaper = false,
  label = 'TRL',
}: {
  areas: readonly ReadinessArea[];
  readAt: string;
  now: Date;
  /** The reader's clock, minutes east of UTC. */
  offsetMinutes: number;
  since?: string;
  onPaper?: boolean;
  /** What a level is called: *Level* where one project is shown and it has a ladder. */
  label?: LevelLabel;
}) {
  return (
    <p className="hatch-readiness-lead">
      {leadParts(areas, readAt, now, offsetMinutes, since, onPaper, label).map((segment, i) => (
        <span key={i} className="hatch-readiness-lead__part">
          {i > 0 && ' · '}
          {segment.map((p, j) =>
            p.warn ? (
              <span key={j} className="hatch-readiness-lead__warn">
                {p.text}
              </span>
            ) : p.strong ? (
              <strong key={j}>{p.text}</strong>
            ) : (
              p.text
            ),
          )}
        </span>
      ))}
    </p>
  );
}

/** The page under its gate and its load, apart from both so a test can draw it from props. */
export function ReadinessBody({
  read,
  marks,
  now,
  offsetMinutes,
  scopeKeys,
  canShape = false,
  post,
  onChanged,
  since,
  openArea,
  openPace,
  onPaceClosed,
  onView,
}: {
  read: ReadinessRead;
  /** The projects' own marks, for the line above each project's rows. */
  marks: Project[];
  now: Date;
  /** The reader's clock, minutes east of UTC. */
  offsetMinutes: number;
  /** The tab's scope, for the links an open area's capabilities draw to their ambition and epics. */
  scopeKeys: string[];
  /** Whether a person may add, rename, move and remove areas (`mayShape`): a key's browser and a signed-out one may not. */
  canShape?: boolean;
  /** What the "Post to Slack on a schedule" press needs, given to a person who may set a schedule: the projects the page is
      narrowed to, or every project where it is not. Without it there is no press. */
  post?: { projects: Project[]; isScoped: boolean };
  /** Reads the page again once a write has gone through. */
  onChanged?: () => Promise<void> | void;
  /** The "Since" control: what was chosen, where the read's instant came from, and how to choose again. */
  since?: { choice: SinceChoice; basis: ChangeBasis; onChoose: (choice: SinceChoice) => void };
  /** The area the address asks to have open and in view. */
  openArea?: number;
  /** The key of the project whose pace the address asks to have open. */
  openPace?: string;
  /** Takes `pace` out of the address once that dialog closes. */
  onPaceClosed?: () => void;
  /** Changes the side of the page; left off, no switch is drawn. */
  onView?: (mode: ReadinessMode) => void;
}) {
  const areas = areasOf(read.projects);
  /* The shared parts - the heading, the lead line, the column heads, the bands and About - follow a ladder only where
     exactly one project is shown. */
  const one = read.projects.length === 1 ? read.projects[0] : null;
  const shape = canShape && onChanged !== undefined;
  const chooser = since !== undefined && read.projects.length > 0;
  const adder = shape && read.projects.length > 0;
  const downloader = read.projects.length > 0;
  /* Shown even where no area exists yet: a room can be scheduled before areas are written. */
  const poster = post !== undefined;
  const headLabel = sinceHead(read.since, now, offsetMinutes);
  /* The one Shape the next levels dialog, held here: what a press did stays up while the page is read again, and a
     dialog inside a row could be drawn anew by that read. `areaId` is the area it was opened from. */
  const [asking, setAsking] = useState<{ projectId: number; areaId?: number } | null>(null);
  const askFor = (areaId: number) => {
    const project = read.projects.find((p) => p.areas.some((a) => a.id === areaId));
    if (project) setAsking({ projectId: project.id, areaId });
  };
  const closeAsk = () => {
    const from = asking?.areaId;
    setAsking(null);
    if (from === undefined) return;
    /* The press in the area's detail is gone once the ask is on its way, so focus goes to the area's name instead. */
    setTimeout(() => {
      if (document.activeElement === document.body) {
        document.querySelector<HTMLElement>(`[aria-controls="readiness-detail-${from}"]`)?.focus();
      }
    });
  };

  /* The Pace dialog: the project it was pressed open on, else the one the address names. */
  const [pacing, setPacing] = useState<number | null>(null);
  const addressed =
    openPace === undefined ? undefined : read.projects.find((p) => p.key.toLowerCase() === openPace.toLowerCase())?.id;
  const paceOn = pacing ?? addressed ?? null;
  const closePace = () => {
    setPacing(null);
    if (openPace !== undefined) onPaceClosed?.();
  };
  const pacer = read.projects.length > 0;

  return (
    <div className="hatch-page hatch-readiness-page">
      <ReadinessHeader
        laddered={one?.ladder != null}
        onView={onView}
        actions={
          chooser || adder || pacer || downloader || poster ? (
            <>
              {chooser && (
                <>
                  <ReadinessSince
                    label={sincePressLabel(since.choice, headLabel)}
                    choice={since.choice}
                    today={dayOf(now.getTime(), offsetMinutes)}
                    onChoose={since.onChoose}
                  />
                  {since.basis === 'week' && <span className="hatch-readiness-since-note">{FIRST_VISIT_NOTE}</span>}
                </>
              )}
              {adder && <AddAreaButton projects={read.projects} onChanged={onChanged} />}
              {adder && (
                <Button
                  variant="secondary"
                  className="hatch-readiness-shape-press"
                  onClick={() => setAsking({ projectId: (read.projects.find((p) => p.areas.length > 0) ?? read.projects[0]).id })}
                >
                  Shape the next levels
                </Button>
              )}
              {pacer && (
                <Button
                  variant="secondary"
                  className="hatch-readiness-pace-press"
                  onClick={() => setPacing((read.projects.find((p) => p.areas.length > 0) ?? read.projects[0]).id)}
                >
                  Pace
                </Button>
              )}
              {downloader && (
                <ReadinessDownloadButton projects={read.projects} since={read.since} now={now} offsetMinutes={offsetMinutes} />
              )}
              {poster && <ReadinessScheduleButton projects={post.projects} isScoped={post.isScoped} now={now} />}
            </>
          ) : undefined
        }
      />

      <ReadinessLead areas={areas} readAt={read.readAt} now={now} offsetMinutes={offsetMinutes} since={read.since} label={labelOf(one?.ladder)} />

      {read.projects.length === 0 ? (
        <EmptyState message="No project in scope has an area yet." />
      ) : (
        <ReadinessChart
          projects={read.projects}
          levels={read.levels}
          marks={marks}
          scopeKeys={scopeKeys}
          now={now}
          since={read.since}
          offsetMinutes={offsetMinutes}
          canShape={shape}
          onChanged={onChanged}
          onShapeNext={askFor}
          openArea={openArea}
        />
      )}

      {asking !== null && adder && (
        <ShapeNextLevelsDialog
          projects={read.projects}
          projectId={asking.projectId}
          areaId={asking.areaId}
          scopeKeys={scopeKeys}
          onChanged={onChanged}
          onClose={closeAsk}
        />
      )}

      {paceOn !== null && pacer && (
        <ReadinessPaceDialog projects={read.projects} projectId={paceOn} onChanged={onChanged} onClose={closePace} />
      )}

      <ReadinessLegend />

      <ReadinessScale
        levels={read.levels}
        stages={read.stages}
        counts={levelCounts(areas)}
        project={one ? { name: one.name, ladder: one.ladder } : undefined}
      />
    </div>
  );
}

