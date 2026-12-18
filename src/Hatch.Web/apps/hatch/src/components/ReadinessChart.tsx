import { ProjectMark } from '@hatch/ui';
import { TrlBand } from './TrlBand';
import { ReadinessRow } from './ReadinessRow';
import { STAGES } from '../lib/trl';
import { areasOf, bandCounts, counted } from '../lib/readiness';
import { projectLogoUrl } from '../lib/projectLogo';
import type { Project, ReadinessArea, ReadinessLevel, ReadinessProject } from '../types';

/** The four stage bands over the nine level columns, each with the count of areas standing in it. They count the whole
    scope, so the summary and the chart share one axis. */
function Bands({ areas }: { areas: ReadinessArea[] }) {
  const counts = bandCounts(areas);

  return (
    <div className="hatch-readiness-top">
      <span className="hatch-readiness-top__label">Areas by stage</span>
      <div className="hatch-readiness-bands">
        {STAGES.map((stage) => (
          <div key={stage.id} className={`hatch-readiness-bands__band hatch-readiness-bands__band--${stage.id}`}>
            <TrlBand stage={stage} count={counts[stage.id]} />
          </div>
        ))}
      </div>
    </div>
  );
}

/** The column heads: each level's number and name. The name's meaning is a `title`, which a mouse shows on hover and a
    touch screen does not show at all. */
function Heads({ levels }: { levels: ReadinessLevel[] }) {
  return (
    <div className="hatch-readiness-heads" aria-hidden="true">
      <span className="hatch-readiness-heads__label">Area</span>
      <span className="hatch-readiness-heads__label hatch-readiness-heads__trl">TRL</span>
      <div className="hatch-readiness-heads__levels">
        {levels
          .filter((l) => l.level > 0)
          .map((l) => (
            <span key={l.level} className="hatch-readiness-heads__level" title={l.meaning}>
              <span className="hatch-readiness-heads__number">{l.level}</span>
              <span className="hatch-readiness-heads__name">{l.name}</span>
            </span>
          ))}
      </div>
    </div>
  );
}

/** One project's rows. Where the scope holds several, a line of its mark, key, name and count of areas heads them. */
function ProjectRows({
  project,
  mark,
  headed,
}: {
  project: ReadinessProject;
  mark: Project | undefined;
  headed: boolean;
}) {
  const byId = new Map(project.areas.map((a) => [a.id, a]));
  const n = counted(project.areas).length;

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
          {project.name} has no areas yet. A person adds one with <code>POST /api/projects/{project.id}/areas</code>.
        </p>
      ) : (
        <ul className="hatch-readiness-rows">
          {project.areas.map((area) => (
            <ReadinessRow key={area.id} area={area} parent={area.parentId === null ? undefined : byId.get(area.parentId)} />
          ))}
        </ul>
      )}
    </section>
  );
}

/** The chart: one card, one grid for the bands, the heads and every row, so every column lines up top to bottom. */
export function ReadinessChart({
  projects,
  levels,
  marks,
}: {
  projects: ReadinessProject[];
  levels: ReadinessLevel[];
  /** The projects' own colours and marks, by id; a project with none is drawn by its letters. */
  marks: Project[];
}) {
  return (
    <div className="hatch-readiness-chart">
      <Bands areas={areasOf(projects)} />
      <Heads levels={levels} />
      {projects.map((project) => (
        <ProjectRows
          key={project.id}
          project={project}
          mark={marks.find((m) => m.id === project.id)}
          headed={projects.length > 1}
        />
      ))}
    </div>
  );
}
