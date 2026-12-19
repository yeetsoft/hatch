import { useCallback } from 'react';
import type { ReactNode } from 'react';
import { Button, EmptyState, PageHeader } from '@hatch/ui';
import { getReadiness } from '../api/client';
import { AddAreaButton } from '../components/AreaDialogs';
import { ReadinessChart } from '../components/ReadinessChart';
import { ReadinessScale } from '../components/ReadinessScale';
import { ScopeGate } from '../components/ScopeGate';
import { TrlDot } from '../components/TrlDot';
import { areasOf, inScope, leadParts, levelCounts } from '../lib/readiness';
import { mayShape } from '../lib/readinessShaping';
import { LOOKS, LOOK_WORDS } from '../lib/trl';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import { usePrintLight } from '../lib/usePrintLight';
import { useScope } from '../lib/useScope';
import type { Project, ReadinessRead } from '../types';

/** What the page draws: the read, narrowed to the projects in scope, and the scope it was made for. */
export interface ReadinessView {
  read: ReadinessRead;
  /** The scope this was fetched under, so a read made before the provider's list landed is never drawn. */
  scopeKey: string;
}

/**
 * Every area of the projects in scope as one chart on the Technology Readiness Level (TRL) scale, with what stops each
 * one. The server takes one project or none, so one project in scope is asked for by itself, and more are read together
 * and narrowed here.
 */
export function ReadinessPage() {
  return (
    <ScopeGate>
      <ReadinessContent />
    </ScopeGate>
  );
}

function ReadinessContent() {
  usePrintLight();
  const scope = useScope();
  const { me } = useMe();
  const scopeKey = scope.isScoped ? scope.keys.join(',') : '';

  const load = useCallback(async (): Promise<ReadinessView> => {
    const read = await getReadiness(scope.isScoped && scope.ids.length === 1 ? scope.ids[0] : undefined);
    return { read: { ...read, projects: inScope(read.projects, scope.isScoped ? scope.ids : []) }, scopeKey };
  }, [scope.isScoped, scope.ids, scopeKey]);

  const { data, error, reload } = useLoaded<ReadinessView>(load);

  if (error && !data) return <ReadinessFailed error={error} onRetry={reload} />;
  if (!data || !scope.loaded || data.scopeKey !== scopeKey) return <p className="text-muted">Loading…</p>;

  return (
    <ReadinessBody
      read={data.read}
      marks={scope.allProjects}
      now={new Date()}
      offsetMinutes={-new Date().getTimezoneOffset()}
      scopeKeys={scope.isScoped ? scope.keys : []}
      canShape={mayShape(me)}
      onChanged={reload}
    />
  );
}

/** What stays where the read fails: the header, what failed and a way to ask again. */
export function ReadinessFailed({ error, onRetry }: { error: string; onRetry: () => void }) {
  return (
    <div className="hatch-page">
      <ReadinessHeader />
      <div className="hatch-readiness-failed" role="alert">
        <p className="text-danger">Readiness could not be read: {error}</p>
        <Button onClick={onRetry}>Try again</Button>
      </div>
    </div>
  );
}

/** The page's heading: the title and a line ending in the link that opens the scale. */
export function ReadinessHeader({ actions }: { actions?: ReactNode } = {}) {
  return (
    <PageHeader
      title="Readiness"
      description={
        <>
          Where each area of the product stands on the nine-level Technology Readiness scale, read from the capabilities
          that hold.{' '}
          <a href="#about-trl" className="hatch-readiness-link" onClick={openScale}>
            How TRL works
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
    </ul>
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
  onChanged,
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
  /** Reads the page again once a write has gone through. */
  onChanged?: () => Promise<void> | void;
}) {
  const areas = areasOf(read.projects);
  const shape = canShape && onChanged !== undefined;

  return (
    <div className="hatch-page hatch-readiness-page">
      <ReadinessHeader
        actions={
          shape && read.projects.length > 0 ? <AddAreaButton projects={read.projects} onChanged={onChanged} /> : undefined
        }
      />

      <p className="hatch-readiness-lead">
        {leadParts(areas, read.readAt, now, offsetMinutes).map((segment, i) => (
          <span key={i} className="hatch-readiness-lead__part">
            {i > 0 && ' · '}
            {segment.map((p, j) => (p.strong ? <strong key={j}>{p.text}</strong> : p.text))}
          </span>
        ))}
      </p>

      {read.projects.length === 0 ? (
        <EmptyState message="No project in scope has an area yet." />
      ) : (
        <ReadinessChart
          projects={read.projects}
          levels={read.levels}
          marks={marks}
          scopeKeys={scopeKeys}
          now={now}
          canShape={shape}
          onChanged={onChanged}
        />
      )}

      <ReadinessLegend />

      <ReadinessScale levels={read.levels} stages={read.stages} counts={levelCounts(areas)} />
    </div>
  );
}

