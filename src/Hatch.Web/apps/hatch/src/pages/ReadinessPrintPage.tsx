import { useCallback, useState } from 'react';
import { useSearchParams } from 'react-router-dom';
import { ProjectMark } from '@hatch/ui';
import paperCss from '../paper.css?inline';
import { getReadiness } from '../api/client';
import { ReadinessCapabilities } from '../components/ReadinessDetail';
import { ReadinessChart } from '../components/ReadinessChart';
import { ReadinessGoal } from '../components/ReadinessGoal';
import { ReadinessScale } from '../components/ReadinessScale';
import { dayOf, localDay } from '../lib/ambitionLanes';
import { reportDate } from '../lib/ambitionReport';
import { HttpError } from '../lib/errors';
import { readInjected, type PrintedReadiness, type ReadinessWritten } from '../lib/printedReadiness';
import { projectLogoUrl } from '../lib/projectLogo';
import { areasOf, levelCounts } from '../lib/readiness';
import { labelOf, levelsOf } from '../lib/readinessLadder';
import { narrowRead } from '../lib/readinessNarrow';
import { areasById, fullName, movedLines } from '../lib/readinessPrint';
import { sinceDay } from '../lib/readinessSince';
import { useLightPage } from '../lib/useLightPage';
import { useLoaded } from '../lib/useLoaded';
import { useReadyMark } from '../lib/useReadyMark';
import { ScopeProvider, useScope } from '../lib/useScope';
import type { ReadinessRead } from '../types';
import { ReadinessLead, ReadinessLegend } from './ReadinessPage';

/** What stands where the sheet would: no project named, or none the reader can see. */
export const NO_PROJECT = 'Readiness is printed for one project: name one the reader can see.';

const LOADING = 'Loading the readiness…';

/**
 * `/readiness/print`: the readiness of one project laid out for Letter paper, which is what the PDF prints. It takes the
 * PDF route's arguments - `projectId`, `since`, `written` (`client` where left out, or `team`) and `leaveOut`, an area id,
 * repeated - and draws the file written for that reader, with none of the app's chrome.
 *
 * A read put on the window is drawn as it is and nothing is read. With none, the page reads what the Readiness page
 * reads, as the signed-in person.
 */
export function ReadinessPrintPage() {
  useLightPage();
  const [injected] = useState(readInjected);

  return (
    <>
      {/* In the page rather than the bundle's stylesheet: its `@page` and its rules on the document must not reach any
          other screen's printing. */}
      <style>{paperCss}</style>
      {injected ? (
        <PrintedReadinessSheet data={injected} />
      ) : (
        <ScopeProvider>
          <ReadSheet />
        </ScopeProvider>
      )}
    </>
  );
}

/** The whole number an address names, or null for anything else. */
const idOf = (value: string | null): number | null => {
  if (value === null || !/^\d+$/.test(value)) return null;

  const id = Number(value);
  return Number.isSafeInteger(id) && id > 0 ? id : null;
};

/** The sheet from the live read, once it and the project's mark have landed. */
function ReadSheet() {
  const [params] = useSearchParams();
  const scope = useScope();
  const projectId = idOf(params.get('projectId'));
  const since = params.get('since') ?? undefined;
  const written: ReadinessWritten = params.get('written') === 'team' ? 'team' : 'client';
  const leaveOut = params.getAll('leaveOut').flatMap((value) => idOf(value) ?? []);

  /* A project that is not there, or not the reader's, is a 404: the sentence, not an error. */
  const load = useCallback(async (): Promise<ReadinessRead | null> => {
    if (projectId === null) return null;

    try {
      return await getReadiness(projectId, since);
    } catch (err) {
      if (err instanceof HttpError && err.status === 404) return null;
      throw err;
    }
  }, [projectId, since]);
  const { data, error } = useLoaded<ReadinessRead | null>(load);

  if (projectId === null) return <p className="hatch-paper__message text-muted">{NO_PROJECT}</p>;
  if (error !== null) return <p className="hatch-paper__message text-danger">{error}</p>;
  if (data === null || !scope.loaded) return <p className="hatch-paper__message text-muted">{LOADING}</p>;

  const read = { ...data, projects: data.projects.filter((project) => project.id === projectId) };
  const readProject = read.projects[0];
  if (!readProject) return <p className="hatch-paper__message text-muted">{NO_PROJECT}</p>;

  const mark = scope.allProjects.find((project) => project.id === projectId);

  return (
    <PrintedReadinessSheet
      data={{
        read: narrowRead(read, leaveOut),
        project: {
          key: readProject.key,
          name: readProject.name,
          color: mark?.color ?? null,
          logo: mark ? projectLogoUrl(mark) : null,
        },
        written,
        offsetMinutes: -new Date().getTimezoneOffset(),
      }}
    />
  );
}

/** The head of the sheet: the project's mark and name, *Readiness* over it, and the day it was read on the right. */
export function ReadinessMasthead({
  project,
  readAt,
  offsetMinutes,
}: {
  project: PrintedReadiness['project'];
  readAt: string;
  offsetMinutes: number;
}) {
  const day = dayOf(Date.parse(readAt), offsetMinutes);

  return (
    <header className="hatch-ambition-report-masthead">
      <div className="hatch-ambition-report-about">
        <p className="hatch-ambition-report-kicker">Readiness</p>
        <h1 className="hatch-ambition-report-title">
          {/* The heading says the name; the mark beside it adds nothing to hear. */}
          <span className="hatch-ambition-report-logo" aria-hidden="true">
            <ProjectMark letters={project.key} color={project.color} logoUrl={project.logo} size="lg" title={project.name} />
          </span>
          <span>{project.name}</span>
        </h1>
      </div>
      <div className="hatch-ambition-report-when">
        <time className="hatch-ambition-report-date" dateTime={day}>
          {reportDate(localDay(day))}
        </time>
      </div>
    </header>
  );
}

/**
 * The readiness on paper, drawn from one object. The first page holds the masthead, the lead line, the chart, and the
 * goals and what moved; the team's file adds the legend and the capabilities. About TRL starts a sheet of its own, last.
 * It carries `data-ready` once all of it has drawn.
 */
export function PrintedReadinessSheet({ data }: { data: PrintedReadiness }) {
  const { read, project, written, offsetMinutes } = data;
  const now = new Date(read.readAt);
  const [sheet, ready] = useReadyMark();

  const team = written === 'team';
  const paper = team ? 'team' : 'client';
  const areas = areasOf(read.projects);
  const byId = areasById(areas);
  const withGoal = areas.filter((area) => area.goal);
  const moved = movedLines(areas, now, offsetMinutes);
  const since = sinceDay(read.since, now, offsetMinutes);
  /* The sheet is one project's: its ladder, where it has one, gives the lead, the goals, the capabilities and About their words. */
  const ladder = read.projects[0]?.ladder ?? null;
  const label = labelOf(ladder);
  const levels = levelsOf(read.levels, ladder);

  return (
    <article
      className="hatch-readiness-sheet hatch-paper"
      aria-label="Readiness"
      data-ready={ready ? 'true' : undefined}
      ref={sheet}
    >
      <div className="hatch-paper__page">
        <ReadinessMasthead project={project} readAt={read.readAt} offsetMinutes={offsetMinutes} />
        <ReadinessLead areas={areas} readAt={read.readAt} now={now} offsetMinutes={offsetMinutes} since={read.since} onPaper label={label} />
        <ReadinessChart
          projects={read.projects}
          levels={read.levels}
          marks={[]}
          scopeKeys={[]}
          now={now}
          since={read.since}
          offsetMinutes={offsetMinutes}
          paper={paper}
        />
        {team && <ReadinessLegend />}

        {withGoal.length > 0 && (
          <section className="hatch-readiness-sheet__part" aria-labelledby="readiness-goals">
            <h2 id="readiness-goals" className="hatch-readiness-sheet__heading">
              Goals
            </h2>
            {withGoal.map((area) => (
              <ReadinessGoal
                key={area.id}
                area={area}
                levels={levels}
                label={label}
                scopeKeys={[]}
                now={now}
                paper={paper}
                title={fullName(area, byId)}
              />
            ))}
          </section>
        )}

        <section className="hatch-readiness-sheet__part" aria-labelledby="readiness-moved">
          <h2 id="readiness-moved" className="hatch-readiness-sheet__heading">
            What moved since {since}
          </h2>
          {moved.length === 0 ? (
            <p className="hatch-readiness-sheet__none">No area moved since {since}</p>
          ) : (
            <ul className="hatch-readiness-sheet__moved">
              {moved.map((line) => (
                <li key={line}>{line}</li>
              ))}
            </ul>
          )}
        </section>

        {team && (
          <section className="hatch-readiness-sheet__part" aria-labelledby="readiness-capabilities">
            <h2 id="readiness-capabilities" className="hatch-readiness-sheet__heading">
              Capabilities
            </h2>
            {areas
              .filter((area) => area.level !== null)
              .map((area) => (
                <div key={area.id} className="hatch-readiness-sheet__area">
                  <h3 className="hatch-readiness-sheet__area-name">{fullName(area, byId)}</h3>
                  <ReadinessCapabilities area={area} levels={levels} now={now} offsetMinutes={offsetMinutes} paper />
                </div>
              ))}
          </section>
        )}
      </div>
      <div className="hatch-paper__page hatch-paper__page--next">
        <ReadinessScale
          levels={read.levels}
          stages={read.stages}
          counts={levelCounts(areas)}
          paper
          project={read.projects[0] ? { name: read.projects[0].name, ladder } : undefined}
        />
      </div>
    </article>
  );
}
