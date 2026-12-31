import { useCallback } from 'react';
import { Link, useSearchParams } from 'react-router-dom';
import { EmptyState, PageHeader, Table } from '@hatch/ui';
import { getProjects, getTimeSplit } from '../api/client';
import { Facet } from '../components/Facet';
import { ProjectsFacet } from '../components/ProjectsFacet';
import type { Category } from '../lib/category';
import { CATEGORY_OPTIONS, resolveCategory, withCategory } from '../lib/reportCategory';
import { ReportWindowControls } from '../components/ReportWindowControls';
import { TimeSplitChart, TimeSplitLegend } from '../components/TimeSplitChart';
import { shortDay } from '../lib/ambitionReport';
import {
  emptyWords,
  isEmpty,
  longestFirst,
  reasonWords,
  resolveMeasure,
  resolveType,
  spanWords,
  topReason,
  withMeasure,
  withTicket,
  withType,
  TICKET,
} from '../lib/timeSplit';
import type { Measure } from '../lib/timeSplit';
import { noProjectWords, reportProjects, withProjects } from '../lib/timeline';
import { useLoaded } from '../lib/useLoaded';
import { hasMultipleProjects } from '../lib/useProjects';
import { useReportWindow } from '../lib/useReportWindow';
import { useScope } from '../lib/useScope';
import { ISSUE_TYPES } from '../types';
import type { IssueType, Project, TimeSplit } from '../types';

/** The reads this page is made of, arriving together so the chart is never
    drawn with its project marks still to come. */
interface TimeSplitView {
  /** `null` when no project is chosen: the read is not made. */
  answer: TimeSplit | null;
  projects: Project[];
}

interface BodyProps {
  answer: TimeSplit | null;
  projects: Project[];
  measure: Measure;
  /** The key of the ticket whose own bar is drawn, or null for none. */
  ticket: string | null;
  now: Date;
  onTicket: (key: string | null) => void;
}

/**
 * What the page shows once the answer is in: the window, a bar a project and
 * one for the board, the legend, and a table of the tickets behind them,
 * longest first. No answer at all - no project chosen - is its own sentence,
 * and no ticket finished is another; neither draws a chart.
 *
 * Pure of the load and of the URL, so a test can render it from props - there
 * is no DOM runner to drive `useLoaded`.
 */
export function TimeSplitBody({ answer, projects, measure, ticket, now, onTicket }: BodyProps) {
  if (answer === null) return <EmptyState message={noProjectWords()} />;
  if (isEmpty(answer)) return <EmptyState message={emptyWords()} />;

  const day = (iso: string) => shortDay(new Date(iso), now);

  return (
    <>
      <p className="text-muted">
        {day(answer.from)} to {day(answer.to)}.
      </p>

      <TimeSplitChart answer={answer} projects={projects} measure={measure} ticket={ticket} />

      {measure === 'median' && <p className="text-muted">Medians do not add up to one ticket.</p>}

      <TimeSplitLegend />

      <Table scroll className="hatch-time-split-table">
        <thead>
          <tr>
            <th scope="col">Ticket</th>
            <th scope="col">Title</th>
            <th scope="col">Took</th>
            <th scope="col">Mostly</th>
            <th scope="col">On the chart</th>
          </tr>
        </thead>
        <tbody>
          {longestFirst(answer.tickets).map((t) => (
            <tr key={t.key} className={t.key === ticket ? 'hatch-time-split-chosen' : undefined}>
              <td data-label="Ticket">
                <Link to={`/issues/${t.key}`}>{t.key}</Link>
              </td>
              <td data-label="Title">{t.title}</td>
              <td data-label="Took">{spanWords(t)}</td>
              <td data-label="Mostly">{reasonWords(topReason(t))}</td>
              <td>
                <button
                  type="button"
                  className="hatch-time-split-pick"
                  aria-pressed={t.key === ticket}
                  aria-label={`Draw ${t.key} on the chart`}
                  onClick={() => onTicket(t.key === ticket ? null : t.key)}
                >
                  {t.key === ticket ? 'Drawn' : 'Draw'}
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </Table>
    </>
  );
}

const MEASURES: { value: Measure; text: string }[] = [
  { value: 'share', text: 'Share of hours' },
  { value: 'median', text: 'Median ticket' },
];

/**
 * How finished tickets' time split between an agent working and each kind of
 * waiting, per project and for the board.
 *
 * The window comes off the URL's `from` and `to`, or a `range` shorthand, and
 * falls back to the last seven days; the controls write `from` and `to`. The
 * URL also carries `project` (repeated keys), `type`, `category`, `measure` and `ticket`,
 * which their own controls write - every choice is in the address bar.
 *
 * Under a scoped tab it offers, reads and filters only the scope's projects.
 * Nothing is fetched until the project list is known, so the first request is
 * already the right one - the reader is a component of its own so that wait is
 * not inside `load`.
 */
export function TimeSplitReportPage() {
  const { keys, loaded } = useScope();

  if (!loaded) return <p className="text-muted">Loading…</p>;

  return <TimeSplitReader keys={keys} />;
}

function TimeSplitReader({ keys }: { keys: string[] }) {
  const [params, setParams] = useSearchParams();

  const { from, to, now, offsetMinutes, move } = useReportWindow(7);

  const search = params.toString();

  const load = useCallback(async (): Promise<TimeSplitView> => {
    const projects = await getProjects();
    const query = new URLSearchParams(search);

    /* The read waits on the project list: the URL holds keys, and the route
       takes ids. */
    const { chosen, narrowed } = reportProjects(query, projects, keys);

    /* No project chosen makes no read: `narrowed` is `[]` then, and an empty
       list appends nothing, so the server would read every project. */
    if (chosen.length === 0) return { answer: null, projects };

    /* The server's types equal `ISSUE_TYPES`, and `resolveType` only returns
       one of them, so the type cannot be refused. */
    const answer = await getTimeSplit({
      from,
      to,
      projectId: narrowed?.map((p) => p.id),
      type: resolveType(query),
      category: resolveCategory(query),
    });

    return { answer, projects };
  }, [from, to, search, keys]);

  const { data, error } = useLoaded<TimeSplitView>(load);

  /* Replace rather than push: ticking a project is not a place somebody wants
     Back to walk them through. */
  function chooseProjects(chosenKeys: string[]) {
    const { offered } = reportProjects(params, data?.projects ?? [], keys);

    setParams(withProjects(params, chosenKeys, offered.map((p) => p.key)), { replace: true });
  }

  const type = resolveType(params);
  const category = resolveCategory(params);
  const measure = resolveMeasure(params);
  const ticket = params.get(TICKET) || null;

  if (error && !data) return <p className="text-danger">{error}</p>;
  if (!data) return <p className="text-muted">Loading…</p>;

  const { offered, chosen } = reportProjects(params, data.projects, keys);

  return (
    <div className="hatch-page">
      <PageHeader
        title="Where the time went"
        description="How finished tickets' time split between work and each kind of waiting."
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
            <div className="hatch-timeline-controls" role="group" aria-label="Filters">
              {hasMultipleProjects(offered) && (
                <ProjectsFacet projects={offered} chosen={chosen.map((p) => p.key)} onChange={chooseProjects} />
              )}
              <Facet
                label="Type"
                lit={type !== null}
                value={type ?? ''}
                options={[{ value: '', text: 'All' }, ...ISSUE_TYPES.map((t) => ({ value: t, text: t }))]}
                onChange={(value) =>
                  setParams(withType(params, value === '' ? null : (value as IssueType)), { replace: true })
                }
              />
              <Facet
                label="Category"
                lit={category !== null}
                value={category ?? ''}
                options={CATEGORY_OPTIONS}
                onChange={(value) =>
                  setParams(withCategory(params, value === '' ? null : (value as Category)), { replace: true })
                }
              />
              <Facet
                label="Show"
                lit={measure !== 'share'}
                value={measure}
                options={MEASURES}
                onChange={(value) => setParams(withMeasure(params, value as Measure), { replace: true })}
              />
            </div>
          </>
        }
      />

      {error && <p className="text-danger">{error}</p>}

      <TimeSplitBody
        answer={data.answer}
        projects={data.projects}
        measure={measure}
        ticket={ticket}
        now={now}
        onTicket={(key) => setParams(withTicket(params, key), { replace: true })}
      />
    </div>
  );
}
