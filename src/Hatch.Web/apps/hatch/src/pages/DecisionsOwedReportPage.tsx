import { useCallback } from 'react';
import { useSearchParams } from 'react-router-dom';
import { EmptyState, PageHeader, ProjectMark, Table } from '@hatch/ui';
import { getDecisionsOwed, getProjects } from '../api/client';
import { ProjectsFacet } from '../components/ProjectsFacet';
import { ReportWindowControls } from '../components/ReportWindowControls';
import { shortDay } from '../lib/ambitionReport';
import { actorWords, barsOf, chartLabel, limitFraction, plotTop, waitWords } from '../lib/decisionsOwed';
import { projectLogoUrl } from '../lib/projectLogo';
import { noProjectWords, reportProjects, withProjects } from '../lib/timeline';
import { useLoaded } from '../lib/useLoaded';
import { hasMultipleProjects } from '../lib/useProjects';
import { useReportWindow } from '../lib/useReportWindow';
import { useScope } from '../lib/useScope';
import type { DecisionActor, DecisionReasonCount, DecisionsOwed, DecisionsOwedRow, Project, QuestionReason } from '../types';

/** The reads this page is made of, arriving together so the table is never
    drawn with its project marks still to come. */
interface DecisionsView {
  /** `null` when no project is chosen: the read is not made. */
  answer: DecisionsOwed | null;
  projects: Project[];
}

/** One step's slot, in the SVG's own units. The bar is inset inside it, so the
    gap between bars is arithmetic rather than a stroke. */
const SLOT = 4;
const INSET = 0.4;
const HEIGHT = 100;

/** The pattern the pull-request half is filled with: horizontal stripes, which
    the SVG's uneven stretch does not skew. Questions are solid, so colour is
    never the only signal. */
const HATCH_ID = 'hatch-decisions-stripes';

/**
 * The board row's steps as stacked bars: questions solid at the foot, pull
 * requests hatched above. An empty step is a zero-height bar whose full-height
 * slot still carries a title. The limit is a stroke where every other mark is a
 * fill, so it carries `vector-effect: non-scaling-stroke`; its number is HTML,
 * since SVG text would stretch.
 */
function DecisionsChart({ row, limit }: { row: DecisionsOwedRow; limit: number | null }) {
  const drawn = barsOf(row.steps, limit);
  const line = limitFraction(row.steps, limit);

  return (
    <div className="hatch-decisions-plotbox">
      <svg
        className="hatch-decisions-plot"
        viewBox={`0 0 ${Math.max(1, drawn.length) * SLOT} ${HEIGHT}`}
        preserveAspectRatio="none"
        role="img"
        aria-label={chartLabel(row.steps, limit)}
      >
        <defs>
          <pattern id={HATCH_ID} patternUnits="userSpaceOnUse" width={SLOT} height={3}>
            <rect className="hatch-decisions-stripe" x={0} y={0} width={SLOT} height={1.5} />
          </pattern>
        </defs>

        {drawn.map((bar, i) => {
          const questionsHeight = HEIGHT * bar.questionsFraction;
          const pullRequestsHeight = HEIGHT * bar.pullRequestsFraction;

          return (
            <g key={bar.at}>
              <rect className="hatch-decisions-slot" x={i * SLOT} y={0} width={SLOT} height={HEIGHT}>
                <title>{bar.label}</title>
              </rect>
              <rect
                className="hatch-decisions-questions"
                x={i * SLOT + INSET}
                y={HEIGHT - questionsHeight}
                width={SLOT - 2 * INSET}
                height={questionsHeight}
              />
              <rect
                className="hatch-decisions-pulls"
                fill={`url(#${HATCH_ID})`}
                x={i * SLOT + INSET}
                y={HEIGHT - questionsHeight - pullRequestsHeight}
                width={SLOT - 2 * INSET}
                height={pullRequestsHeight}
              />
            </g>
          );
        })}

        {line !== null && (
          <line
            className="hatch-decisions-limit-line"
            x1={0}
            x2={drawn.length * SLOT}
            y1={HEIGHT - HEIGHT * line}
            y2={HEIGHT - HEIGHT * line}
          />
        )}
      </svg>

      {line !== null && (
        <span className="hatch-decisions-limit-label" style={{ bottom: `${line * 100}%` }}>
          Limit {limit}
        </span>
      )}
    </div>
  );
}

function ProjectCell({ row, project }: { row: DecisionsOwedRow; project: Project | undefined }) {
  return (
    <td className="hatch-decisions-cell">
      <div className="hatch-card-head">
        {project && (
          <ProjectMark
            size="sm"
            letters={project.key}
            color={project.color}
            icon={project.icon}
            logoUrl={projectLogoUrl(project)}
            title={project.name}
          />
        )}
        <span>{row.key === null ? 'Board' : row.key}</span>
      </div>
    </td>
  );
}

function WindowRow({ row, project }: { row: DecisionsOwedRow; project: Project | undefined }) {
  const w = row.window;

  return (
    <tr>
      <ProjectCell row={row} project={project} />
      <td className="hatch-decisions-cell">{w.asked}</td>
      <td className="hatch-decisions-cell">{w.answered}</td>
      <td className="hatch-decisions-cell">{w.lapsed}</td>
      <td className="hatch-decisions-cell">{w.settled}</td>
      <td className="hatch-decisions-cell">{w.overturned}</td>
      <td className="hatch-decisions-cell">{waitWords(w.medianWaitSeconds)}</td>
      <td className="hatch-decisions-cell">{waitWords(w.p90WaitSeconds)}</td>
      <td className="hatch-decisions-cell">{w.approved}</td>
    </tr>
  );
}

/** The five reasons, in the order the API sends them, as the column heads say them. */
const REASON_HEADS: { reason: QuestionReason; head: string }[] = [
  { reason: 'user-sees', head: 'A user sees it' },
  { reason: 'money', head: 'Costs money' },
  { reason: 'privacy-law', head: 'Privacy or law' },
  { reason: 'hard-to-undo', head: 'Hard to undo' },
  { reason: 'person-only', head: 'Only a person' },
];

/** What was asked for `reason`; `null` is the questions that gave none. A reason
    the read does not list counts as none, never as a blank. */
function reasonCount(reasons: DecisionReasonCount[], reason: QuestionReason | null): number {
  return reasons.find((r) => r.reason === reason)?.count ?? 0;
}

function ReasonRow({ row, project }: { row: DecisionsOwedRow; project: Project | undefined }) {
  const reasons = row.window.reasons;

  return (
    <tr>
      <ProjectCell row={row} project={project} />
      {REASON_HEADS.map(({ reason }) => (
        <td key={reason} className="hatch-decisions-cell">
          {reasonCount(reasons, reason)}
        </td>
      ))}
      <td className="hatch-decisions-cell">{reasonCount(reasons, null)}</td>
    </tr>
  );
}

function ActorRows({ what, actors }: { what: string; actors: DecisionActor[] }) {
  if (actors.length === 0) {
    return (
      <tr>
        <td className="hatch-decisions-cell">
          {what}
        </td>
        <td colSpan={3} className="hatch-decisions-cell text-muted">
          none
        </td>
      </tr>
    );
  }

  return (
    <>
      {actors.map((actor, i) => (
        <tr key={`${actor.kind}:${actor.name}`}>
          {i === 0 ? (
            <td className="hatch-decisions-cell" rowSpan={actors.length}>
              {what}
            </td>
          ) : null}
          <td className="hatch-decisions-cell">{actor.name}</td>
          <td className="hatch-decisions-cell text-muted">{actorWords(actor.kind)}</td>
          <td className="hatch-decisions-cell">{actor.count}</td>
        </tr>
      ))}
    </>
  );
}

interface BodyProps {
  answer: DecisionsOwed | null;
  projects: Project[];
  now: Date;
}

/**
 * What the page shows once the answer is in: the board's steps as a chart, a
 * table of a row per project and one for the board, and who answered and
 * approved. No answer at all - no project chosen - is its own sentence and
 * nothing else.
 *
 * The limit line belongs to a project, so it is drawn only where the read is of
 * exactly one project and that project has a limit. The limit is the project's
 * setting today: no history of it is kept.
 *
 * Pure of the load and of the URL, so a test can render it from props - there
 * is no DOM runner to drive `useLoaded`.
 */
export function DecisionsBody({ answer, projects, now }: BodyProps) {
  if (answer === null) return <EmptyState message={noProjectWords()} />;

  const day = (iso: string) => shortDay(new Date(iso), now);
  const limit = answer.projects.length === 1 ? answer.projects[0].limit : null;
  const row = answer.board;

  return (
    <>
      <p className="text-muted">
        {day(answer.from)} to {day(answer.to)}, {answer.stepMinutes >= 1440 ? 'a bar a day' : 'a bar an hour'}.
        {limit !== null && ' The limit is the project\u2019s setting today, not its setting then.'}
      </p>

      <div className="hatch-decisions">
        <div className="hatch-decisions-legend text-muted">
          <span className="hatch-decisions-key hatch-decisions-key--questions" aria-hidden="true" />
          Questions waiting
          <span className="hatch-decisions-key hatch-decisions-key--pulls" aria-hidden="true" />
          Pull requests waiting
          <span className="hatch-decisions-peak">Scale tops out at {plotTop(row.steps, limit)}</span>
        </div>

        <DecisionsChart row={row} limit={limit} />

        <div className="hatch-decisions-axis text-muted">
          <span>{day(answer.from)}</span>
          <span>{day(answer.to)}</span>
        </div>
      </div>

      <Table scroll>
        <thead>
          <tr>
            <th scope="col">Project</th>
            <th scope="col">Asked</th>
            <th scope="col">Answered</th>
            <th scope="col">Lapsed</th>
            <th scope="col">Settled</th>
            <th scope="col">Overturned</th>
            <th scope="col">Median wait</th>
            <th scope="col">90th percentile wait</th>
            <th scope="col">Approved</th>
          </tr>
        </thead>
        <tbody>
          {answer.projects.map((r) => (
            <WindowRow key={r.projectId} row={r} project={projects.find((p) => p.id === r.projectId)} />
          ))}
          <WindowRow row={answer.board} project={undefined} />
        </tbody>
      </Table>

      <p className="text-muted">
        Settled: the board let the question go ahead on its recommendation after it waited too long. Overturned: how many of those
        a person then overturned.
      </p>

      <h2 className="hatch-decisions-heading">Why they were asked</h2>

      <Table scroll>
        <thead>
          <tr>
            <th scope="col">Project</th>
            {REASON_HEADS.map(({ reason, head }) => (
              <th key={reason} scope="col">
                {head}
              </th>
            ))}
            <th scope="col">No reason given</th>
          </tr>
        </thead>
        <tbody>
          {answer.projects.map((r) => (
            <ReasonRow key={r.projectId} row={r} project={projects.find((p) => p.id === r.projectId)} />
          ))}
          <ReasonRow row={answer.board} project={undefined} />
        </tbody>
      </Table>

      <p className="text-muted">
        A reason is why the question needed a person: a user sees the result, it costs money, it touches privacy or the law, it is hard
        to undo, or only a person can do it. The columns add up to Asked above.
      </p>

      <h2 className="hatch-decisions-heading">Who answered and approved</h2>

      <Table scroll>
        <thead>
          <tr>
            <th scope="col">What</th>
            <th scope="col">Who</th>
            <th scope="col">Kind</th>
            <th scope="col">Count</th>
          </tr>
        </thead>
        <tbody>
          <ActorRows what="Answered" actors={row.window.answeredBy} />
          <ActorRows what="Approved" actors={row.window.approvedBy} />
        </tbody>
      </Table>
    </>
  );
}

/**
 * What waited on a person, per project and for the board, and who answered.
 *
 * The window comes off the URL's `from` and `to`, or a `range` shorthand, and
 * falls back to the last seven days; the controls write `from` and `to`. The
 * URL also carries `project` (repeated keys), which the Projects control writes
 * and the read is scoped by.
 *
 * Under a scoped tab it offers, reads and filters only the scope's projects.
 * Nothing is fetched until the project list is known, so the first request is
 * already the right one - the reader is a component of its own so that wait is
 * not inside `load`.
 */
export function DecisionsOwedReportPage() {
  const { keys, loaded } = useScope();

  if (!loaded) return <p className="text-muted">Loading…</p>;

  return <DecisionsReader keys={keys} />;
}

function DecisionsReader({ keys }: { keys: string[] }) {
  const [params, setParams] = useSearchParams();

  const { from, to, now, offsetMinutes, move } = useReportWindow(7);

  const search = params.toString();

  const load = useCallback(async (): Promise<DecisionsView> => {
    const projects = await getProjects();

    /* The read waits on the project list: the URL holds keys, and the route
       takes ids. */
    const { chosen, narrowed } = reportProjects(new URLSearchParams(search), projects, keys);

    /* No project chosen makes no read: `narrowed` is `[]` then, and an empty
       list appends nothing, so the server would read every project. */
    if (chosen.length === 0) return { answer: null, projects };

    const answer = await getDecisionsOwed({ from, to, projectId: narrowed?.map((p) => p.id) });

    return { answer, projects };
  }, [from, to, search, keys]);

  const { data, error } = useLoaded<DecisionsView>(load);

  /* Replace rather than push: ticking a project is not a place somebody wants
     Back to walk them through. */
  function chooseProjects(chosenKeys: string[]) {
    const { offered } = reportProjects(params, data?.projects ?? [], keys);

    setParams(withProjects(params, chosenKeys, offered.map((p) => p.key)), { replace: true });
  }

  if (error && !data) return <p className="text-danger">{error}</p>;
  if (!data) return <p className="text-muted">Loading…</p>;

  const { offered, chosen } = reportProjects(params, data.projects, keys);

  return (
    <div className="hatch-page">
      <PageHeader
        title="Decisions owed"
        description="How many decisions waited on a person, how long the oldest waited, and who answered."
        className="hatch-timeline-header"
        actions={
          <>
            <ReportWindowControls
              defaultPreset="1w"
              window={{ from, to }}
              now={new Date()}
              offsetMinutes={offsetMinutes}
              onMove={move}
            />
            {hasMultipleProjects(offered) && (
              <div className="hatch-timeline-controls" role="group" aria-label="Filters">
                <ProjectsFacet
                  projects={offered}
                  chosen={chosen.map((p) => p.key)}
                  onChange={chooseProjects}
                />
              </div>
            )}
          </>
        }
      />

      {error && <p className="text-danger">{error}</p>}

      <DecisionsBody answer={data.answer} projects={data.projects} now={now} />
    </div>
  );
}
