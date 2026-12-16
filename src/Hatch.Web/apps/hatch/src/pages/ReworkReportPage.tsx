import { useCallback } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { EmptyState, PageHeader, ProjectMark, Table } from '@hatch/ui';
import { getProjects, getRework } from '../api/client';
import { ProjectsFacet } from '../components/ProjectsFacet';
import { ReportWindowControls } from '../components/ReportWindowControls';
import { shortDay } from '../lib/ambitionReport';
import { projectLogoUrl } from '../lib/projectLogo';
import {
  NO_TRUNK_PRS,
  cellWords,
  changeWords,
  compare,
  dollars,
  oneDecimal,
  whole,
} from '../lib/rework';
import type { ChangeKind } from '../lib/rework';
import { noProjectWords, reportProjects, withProjects } from '../lib/timeline';
import { useLoaded } from '../lib/useLoaded';
import { hasMultipleProjects } from '../lib/useProjects';
import { useReportWindow } from '../lib/useReportWindow';
import { useScope } from '../lib/useScope';
import type { Project, Rework, ReworkPeriod, ReworkPullRequests, ReworkRow } from '../types';

/** The reads this page is made of, arriving together so the table is never
    drawn with its project marks still to come. */
interface ReworkView {
  /** `null` when no project is chosen: the read is not made. */
  answer: Rework | null;
  projects: Project[];
}

interface FigureProps {
  current: number | null;
  previous: number | null;
  kind: ChangeKind;
  format: (n: number) => string;
  /** Lines to add under the figure itself, such as what was left unpriced. */
  note?: string;
  previousNote?: string;
  /** Drawn beside the figure, such as the issues behind an error count. */
  extra?: React.ReactNode;
}

/** One number as the table says it: this window, the window before, and the
    change, a line each. The change is coloured only for a rework figure, and a
    glyph and sign say the same thing without the colour. */
function Figure({ current, previous, kind, format, note, previousNote, extra }: FigureProps) {
  const change = compare(current, previous, kind);

  return (
    <>
      <div className="hatch-rework-now">{cellWords(current, format)}</div>
      {note && <div className="text-muted">{note}</div>}
      {extra}
      <div className="text-muted">
        before: {cellWords(previous, format)}
        {previousNote ? ` (${previousNote})` : ''}
      </div>
      <div className={`hatch-rework-change hatch-rework-change--${change.tone ?? 'same'}`}>
        {changeWords(change, format)}
      </div>
    </>
  );
}

/** One figure drawn in its own cell, read off both windows of a row. */
function Cell(props: FigureProps) {
  return (
    <td className="hatch-rework-cell">
      <Figure {...props} />
    </td>
  );
}

/** "3 unpriced" for a count above zero: unpriced is not free. */
const unpricedNote = (n: number | undefined): string | undefined => (n && n > 0 ? `${n} unpriced` : undefined);

/** The nine cells a trunk project has no pull requests to fill. A row with
    pull requests in either window draws them; the window with none reads
    "none" in each. */
function PullRequestCells({ current, previous }: { current: ReworkPullRequests; previous: ReworkPullRequests | null }) {
  const p = previous;

  return (
    <>
      <Cell current={current.merged} previous={p?.merged ?? null} kind="volume" format={whole} />
      <Cell current={current.fixUpSessions} previous={p?.fixUpSessions ?? null} kind="volume" format={whole} />
      <Cell
        current={current.fixUpSessionsPerPullRequest}
        previous={p?.fixUpSessionsPerPullRequest ?? null}
        kind="rework"
        format={oneDecimal}
      />
      <Cell
        current={current.fixUpCostUsd}
        previous={p?.fixUpCostUsd ?? null}
        kind="volume"
        format={dollars}
        note={unpricedNote(current.fixUpUnpriced)}
        previousNote={unpricedNote(p?.fixUpUnpriced)}
      />
      <Cell
        current={current.fixUpCostUsdPerPullRequest}
        previous={p?.fixUpCostUsdPerPullRequest ?? null}
        kind="rework"
        format={dollars}
      />
      <Cell current={current.builds} previous={p?.builds ?? null} kind="volume" format={whole} />
      <Cell
        current={current.buildsPerPullRequest}
        previous={p?.buildsPerPullRequest ?? null}
        kind="rework"
        format={oneDecimal}
      />
      <Cell current={current.conflicts} previous={p?.conflicts ?? null} kind="volume" format={whole} />
      <Cell
        current={current.conflictsPerPullRequest}
        previous={p?.conflictsPerPullRequest ?? null}
        kind="rework"
        format={oneDecimal}
      />
    </>
  );
}

/** The three issues with the most errored sessions, each a link to its issue. */
function ErroredTop({ period }: { period: ReworkPeriod }) {
  if (period.erroredNoSpendTop.length === 0) return null;

  return (
    <div className="hatch-rework-top">
      {period.erroredNoSpendTop.map((item, i) => (
        <span key={item.key}>
          {i > 0 && ', '}
          <Link to={`/issues/${item.key}`}>{item.key}</Link> ×{item.count}
        </span>
      ))}
    </div>
  );
}

function ReworkTableRow({ row, project }: { row: ReworkRow; project: Project | undefined }) {
  const { current, previous } = row;
  const isBoard = row.key === null;

  return (
    <tr>
      <td className="hatch-rework-cell">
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
          <span>{isBoard ? 'Board' : row.key}</span>
        </div>
      </td>
      <Cell current={current.ticketsDone} previous={previous.ticketsDone} kind="volume" format={whole} />
      <Cell current={current.sessionsOnDone} previous={previous.sessionsOnDone} kind="volume" format={whole} />
      <Cell
        current={current.sessionsPerTicketDone}
        previous={previous.sessionsPerTicketDone}
        kind="rework"
        format={oneDecimal}
      />
      <Cell
        current={current.erroredNoSpend}
        previous={previous.erroredNoSpend}
        kind="rework"
        format={whole}
        extra={<ErroredTop period={current} />}
      />
      {current.pullRequests ? (
        <PullRequestCells current={current.pullRequests} previous={previous.pullRequests} />
      ) : (
        <td colSpan={9} className="hatch-rework-cell text-muted">
          {isBoard ? 'none' : NO_TRUNK_PRS}
        </td>
      )}
    </tr>
  );
}

const HEADS = [
  'Tickets done',
  'Sessions on done',
  'Sessions per ticket',
  'Errored, no spend',
  'Pull requests merged',
  'Fix-up sessions',
  'per pull request',
  'Fix-up cost',
  'per pull request',
  'Builds',
  'per pull request',
  'Conflicts',
  'per pull request',
];

interface BodyProps {
  answer: Rework | null;
  projects: Project[];
  now: Date;
}

/**
 * What the page shows once the answer is in: a line naming the two windows, and
 * a table of a row per project and one for the board. No answer at all - no
 * project chosen - is its own sentence and no table.
 *
 * Pure of the load and of the URL, so a test can render it from props - there
 * is no DOM runner to drive `useLoaded`.
 */
export function ReworkBody({ answer, projects, now }: BodyProps) {
  if (answer === null) return <EmptyState message={noProjectWords()} />;

  const day = (iso: string) => shortDay(new Date(iso), now);

  return (
    <>
      <p className="text-muted">
        This window: {day(answer.from)} to {day(answer.to)}. Window before: {day(answer.previousFrom)} to{' '}
        {day(answer.previousTo)}.
      </p>

      <Table scroll>
        <thead>
          <tr>
            <th scope="col">Project</th>
            {HEADS.map((head, i) => (
              <th key={i} scope="col">
                {head}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {answer.projects.map((row) => (
            <ReworkTableRow key={row.projectId} row={row} project={projects.find((p) => p.id === row.projectId)} />
          ))}
          <ReworkTableRow row={answer.board} project={undefined} />
        </tbody>
      </Table>
    </>
  );
}

/**
 * How much work came back, per project and for the board, beside the window
 * before it of the same length.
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
export function ReworkReportPage() {
  const { keys, loaded } = useScope();

  if (!loaded) return <p className="text-muted">Loading…</p>;

  return <ReworkReader keys={keys} />;
}

function ReworkReader({ keys }: { keys: string[] }) {
  const [params, setParams] = useSearchParams();

  const { from, to, now, offsetMinutes, move } = useReportWindow(7);

  const search = params.toString();

  const load = useCallback(async (): Promise<ReworkView> => {
    const projects = await getProjects();

    /* The read waits on the project list: the URL holds keys, and the route
       takes ids. */
    const { chosen, narrowed } = reportProjects(new URLSearchParams(search), projects, keys);

    /* No project chosen makes no read: `narrowed` is `[]` then, and an empty
       list appends nothing, so the server would read every project. */
    if (chosen.length === 0) return { answer: null, projects };

    const answer = await getRework({ from, to, projectId: narrowed?.map((p) => p.id) });

    return { answer, projects };
  }, [from, to, search, keys]);

  const { data, error } = useLoaded<ReworkView>(load);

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
        title="Rework"
        description="How much work came back, per project, beside the window before."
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

      <ReworkBody answer={data.answer} projects={data.projects} now={now} />
    </div>
  );
}
