import { useCallback, useEffect, useState } from 'react';
import { ProjectMark } from '@hatch/ui';
import { AddAreaButton } from './AreaDialogs';
import { TrlBand } from './TrlBand';
import { ReadinessProposals } from './ReadinessProposals';
import { ReadinessRow } from './ReadinessRow';
import { ReadinessStarted } from './ReadinessStarted';
import { STAGES } from '../lib/trl';
import { labelOf, levelsOf, stageNameOf } from '../lib/readinessLadder';
import type { LevelLabel, ScaleLevel } from '../lib/readinessLadder';
import { areasOf, bandCounts, counted } from '../lib/readiness';
import { sinceHead } from '../lib/readinessSince';
import { reveal, toggle } from '../lib/readinessDetail';
import { projectLogoUrl } from '../lib/projectLogo';
import type { Project, ReadinessArea, ReadinessLadder, ReadinessLevel, ReadinessProject } from '../types';

/** What is open on paper: nothing. */
const EMPTY: ReadonlySet<number> = new Set();

/** What a person who may shape the areas is given to do it with. */
interface Shaping {
  onChanged: () => Promise<void> | void;
  onShapeNext?: (areaId: number) => void;
}

/** The four stage bands over the nine level columns, each with the count of areas standing in it. They count the whole
    scope, so the summary and the chart share one axis. */
function Bands({ areas, ladder }: { areas: ReadinessArea[]; ladder?: ReadinessLadder | null }) {
  const counts = bandCounts(areas);

  return (
    <div className="hatch-readiness-top">
      <span className="hatch-readiness-top__label">Areas by stage</span>
      <div className="hatch-readiness-bands">
        {STAGES.map((stage) => (
          <div key={stage.id} className={`hatch-readiness-bands__band hatch-readiness-bands__band--${stage.id}`}>
            <TrlBand stage={stage} count={counts[stage.id]} label={labelOf(ladder)} name={stageNameOf(stage.word, ladder)} />
          </div>
        ))}
      </div>
    </div>
  );
}

/** The column heads: each level's number and name, then the day what moved is read from. The name's meaning is a
    `title`, which a mouse shows on hover and a touch screen does not show at all. */
function Heads({ levels, label, since, paper }: { levels: ScaleLevel[]; label: LevelLabel; since: string; paper?: boolean }) {
  return (
    <div className="hatch-readiness-heads" aria-hidden="true">
      <span className="hatch-readiness-heads__label">Area</span>
      <span className="hatch-readiness-heads__label hatch-readiness-heads__trl">{label}</span>
      <div className="hatch-readiness-heads__levels">
        {levels
          .filter((l) => l.level > 0)
          .map((l) => (
            <span key={l.level} className="hatch-readiness-heads__level" title={paper ? undefined : l.meaning}>
              <span className="hatch-readiness-heads__number">{l.level}</span>
              <span className="hatch-readiness-heads__name">{l.name}</span>
            </span>
          ))}
      </div>
      <span className="hatch-readiness-heads__label hatch-readiness-heads__since">{since}</span>
    </div>
  );
}

/** One project's rows. Where the scope holds several, a line of its mark, key, name and count of areas heads them. */
function ProjectRows({
  project,
  mark,
  headed,
  levels,
  open,
  onToggle,
  onReveal,
  scopeKeys,
  now,
  offsetMinutes,
  shaping,
  paper,
}: {
  project: ReadinessProject;
  mark: Project | undefined;
  headed: boolean;
  levels: ReadinessLevel[];
  open: ReadonlySet<number>;
  onToggle: (areaId: number) => void;
  onReveal: (areaId: number, capabilityId: number) => void;
  scopeKeys: string[];
  now: Date;
  offsetMinutes: number;
  shaping?: Shaping;
  paper?: 'client' | 'team';
}) {
  const byId = new Map(project.areas.map((a) => [a.id, a]));
  const n = counted(project.areas).length;
  /* Each area reads its own project's words: its ladder's names and meanings, and *Level* where it has one. */
  const rowLevels = levelsOf(levels, project.ladder);
  const label = labelOf(project.ladder);

  return (
    <section className="hatch-readiness-project">
      {headed && (
        <h2 className="hatch-readiness-project__head">
          <ProjectMark
            size="md"
            letters={project.key}
            color={mark?.color ?? null}
            icon={mark?.icon ?? null}
            logoUrl={mark ? projectLogoUrl(mark) : null}
            title={project.name}
          />
          <span className="hatch-readiness-project__key">{project.key}</span>
          <span className="hatch-readiness-project__name">{project.name}</span>
          <span className="hatch-readiness-project__count">{n === 1 ? '1 area' : `${n} areas`}</span>
        </h2>
      )}
      {project.areas.length === 0 ? (
        <p className="hatch-readiness-project__empty">
          {project.name} has no areas yet.
          {shaping && !paper && (
            <>
              {' '}
              <AddAreaButton projects={[project]} projectId={project.id} onChanged={shaping.onChanged} />
            </>
          )}
        </p>
      ) : (
        <ul className="hatch-readiness-rows">
          {project.areas.map((area) => (
            <ReadinessRow
              key={area.id}
              area={area}
              parent={area.parentId === null ? undefined : byId.get(area.parentId)}
              levels={rowLevels}
              label={label}
              open={open.has(area.id)}
              onToggle={onToggle}
              onReveal={onReveal}
              scopeKeys={scopeKeys}
              now={now}
              offsetMinutes={offsetMinutes}
              shape={shaping && { project, onChanged: shaping.onChanged, onShapeNext: shaping.onShapeNext }}
              paper={paper}
            />
          ))}
        </ul>
      )}
      {!paper && <ReadinessProposals proposals={project.proposals ?? []} more={project.proposalsMore ?? 0} />}
      {!paper && <ReadinessStarted starts={project.startedByAgents ?? []} now={now} offsetMinutes={offsetMinutes} />}
    </section>
  );
}

/** The chart: one card, one grid for the bands, the heads and every row, so every column lines up top to bottom.
    Which areas are open, and which capability a dot last asked to scroll into view, live here: several rows may be
    open at once, and pressing a dot opens its area and scrolls that capability's block into view. */
export function ReadinessChart({
  projects,
  levels,
  marks,
  scopeKeys,
  now,
  since,
  offsetMinutes,
  canShape = false,
  onChanged,
  onShapeNext,
  paper,
  openArea,
}: {
  projects: ReadinessProject[];
  levels: ReadinessLevel[];
  /** The projects' own colours and marks, by id; a project with none is drawn by its letters. */
  marks: Project[];
  scopeKeys: string[];
  /** The reader's clock, for how long ago a capability's newest verdict landed. */
  now: Date;
  /** The instant what moved is read from. */
  since: string;
  /** The reader's clock, minutes east of UTC. */
  offsetMinutes: number;
  /** Whether a person may add, rename, move and remove areas from here (`mayShape`). */
  canShape?: boolean;
  /** Reads the page again once a write has gone through. The chart stays mounted across it, so what is open stays
      open: nothing a write changes may key it. */
  onChanged?: () => Promise<void> | void;
  /** Opens the Shape the next levels dialog from an open area, that area ticked. */
  onShapeNext?: (areaId: number) => void;
  /** Drawn for paper, written for the client or for the team: nothing to press, no tooltip and no open detail. */
  paper?: 'client' | 'team';
  /** An area to open and bring into view, from a link. One no row holds does nothing. */
  openArea?: number;
}) {
  const shaping: Shaping | undefined = canShape && onChanged ? { onChanged, onShapeNext } : undefined;
  /* The shared parts - the bands and the column heads - follow a ladder only where exactly one project is shown. */
  const ladder = projects.length === 1 ? projects[0].ladder : null;
  const [open, setOpen] = useState<Set<number>>(() => new Set(openArea === undefined ? [] : [openArea]));
  const [scrollTo, setScrollTo] = useState<number | null>(null);
  const [revealArea, setRevealArea] = useState<number | null>(null);

  useEffect(() => {
    if (openArea === undefined) return;
    setOpen((current) => (current.has(openArea) ? current : new Set(current).add(openArea)));
    setRevealArea(openArea);
  }, [openArea]);

  useEffect(() => {
    if (revealArea === null) return;
    /* The detail's parent is the area's whole row. */
    document.getElementById(`readiness-detail-${revealArea}`)?.parentElement?.scrollIntoView({ block: 'start' });
    setRevealArea(null);
  }, [revealArea]);

  useEffect(() => {
    if (scrollTo === null) return;
    document.getElementById(`capability-${scrollTo}`)?.scrollIntoView({ block: 'center' });
    setScrollTo(null);
  }, [scrollTo]);

  const onToggle = useCallback((areaId: number) => setOpen((current) => toggle(current, areaId)), []);
  const onReveal = useCallback(
    (areaId: number, capabilityId: number) => {
      const { open: next, scrollTo: to } = reveal(open, areaId, capabilityId);
      setOpen(next);
      setScrollTo(to);
    },
    [open],
  );

  return (
    <div className="hatch-readiness-chart hatch-readiness-chart--since">
      <Bands areas={areasOf(projects)} ladder={ladder} />
      <Heads levels={levelsOf(levels, ladder)} label={labelOf(ladder)} since={sinceHead(since, now, offsetMinutes)} paper={paper !== undefined} />
      {projects.map((project) => (
        <ProjectRows
          key={project.id}
          project={project}
          mark={marks.find((m) => m.id === project.id)}
          headed={projects.length > 1}
          levels={levels}
          open={paper ? EMPTY : open}
          onToggle={onToggle}
          onReveal={onReveal}
          scopeKeys={scopeKeys}
          now={now}
          offsetMinutes={offsetMinutes}
          shaping={shaping}
          paper={paper}
        />
      ))}
    </div>
  );
}
