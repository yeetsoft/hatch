import { useCallback, useState } from 'react';
import { ProjectMark } from '@hatch/ui';
import { getAmbitionReport, getStatuses } from '../api/client';
import { AmbitionCards } from './AmbitionCards';
import { AmbitionLanes } from './AmbitionLanes';
import { AmbitionsHeader } from './AmbitionsHeader';
import { ReportComingUp } from './ReportComingUp';
import { ReportDefinitions } from './ReportDefinitions';
import { ReportFigures } from './ReportFigures';
import { ReportLanded } from './ReportLanded';
import { ReportNotes } from './ReportNote';
import { ReportNoteDialog } from './ReportNoteDialog';
import { ReportSummary } from './ReportSummary';
import { ReportToolbar } from './ReportToolbar';
import { isoDay, reportDate, reportTitle, type AmbitionsMode } from '../lib/ambitionReport';
import { projectLogoUrl } from '../lib/projectLogo';
import { canEditNote, reportNotes, writableProjects } from '../lib/reportNote';
import {
  coveringMasthead,
  coveringPeriod,
  pastPeriodLine,
  DEFAULT_COVERING,
  DEFAULT_READER,
  reportLink,
  type Covering,
  type Reader,
} from '../lib/reportSettings';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import { useReportSettings } from '../lib/useReportSettings';
import { useScope } from '../lib/useScope';
import type { AmbitionReport, Project, Status } from '../types';

/** A report with what it was read for, so one read for another scope or period
    is never drawn under this one. */
interface ReportRead {
  report: AmbitionReport;
  readKey: string;
}

/**
 * The Ambitions page in Report mode. The masthead's words come from the
 * project list the scope already holds, and the period and the reader from
 * `useReportSettings`; the figures come from one read of
 * `GET /api/ambitions/report`. It records no visit: reading the report is not
 * looking at what changed.
 *
 * The read is made for the scope and the period, and for nothing else: the
 * reader is not among what it depends on, so pressing Client or Team fetches
 * nothing and only changes the words.
 */
export function AmbitionsReport({ onView }: { onView: (mode: AmbitionsMode) => void }) {
  const scope = useScope();
  const settings = useReportSettings();

  const { from, to } = settings.range;
  /* The scope in force and the period, as one string: `scope.ids` is empty until
     the provider's own project list lands, so a read made before that would be
     unscoped, and this is what tells the two apart. A new period is never drawn
     under an old read. */
  const readKey = `${scope.isScoped ? scope.keys.join(',') : ''}|${from}|${to ?? ''}`;

  const load = useCallback(async (): Promise<ReportRead | null> => {
    if (!scope.loaded) return null;

    return { report: await getAmbitionReport(scope.isScoped ? scope.ids : undefined, from, to), readKey };
  }, [scope.loaded, scope.isScoped, scope.ids, from, to, readKey]);

  const { data, error, reload } = useLoaded<ReportRead | null>(load);
  const { me } = useMe();
  /* The columns say where each open epic stands. A read that fails or is still
     on its way leaves the epic rows out and the rest of the report as it is. */
  const columns = useLoaded<Status[]>(getStatuses);

  const current = data !== null && data.readKey === readKey;

  /* Until the list lands the scope names nothing, and the title would read
     "Every project" for a moment. */
  if (!scope.loaded) return <p className="text-muted">Loading…</p>;

  return (
    <AmbitionReportBody
      projects={scope.projects}
      isScoped={scope.isScoped}
      now={settings.now}
      covering={settings.covering}
      period={settings.period}
      datesName={settings.datesName}
      words={settings.words}
      reader={settings.reader}
      onCovering={settings.setCovering}
      onReader={settings.setReader}
      link={() =>
        reportLink(
          window.location.origin + window.location.pathname,
          new URLSearchParams(window.location.search),
          settings.covering,
          settings.reader,
          scope.keys,
          settings.dates,
        )
      }
      report={current ? data.report : null}
      scopeKeys={scope.keys}
      statuses={columns.data ?? undefined}
      reportError={current ? null : error}
      periodFrom={settings.period.from}
      canEdit={canEditNote(me)}
      onSaved={() => void reload()}
      onView={onView}
    />
  );
}

/** Report mode drawn from props: the heading with its switch, the toolbar, then
    the sheet - the masthead, under it the summary paragraph, under that the
    figures, under those a lane for each ambition, under the lanes a card for
    each, then what landed, then the ambitions that come next, and last the
    definitions and when the board was read. */
export function AmbitionReportBody({
  projects,
  isScoped,
  now,
  covering = DEFAULT_COVERING,
  period = null,
  datesName = null,
  words = 'in these two weeks',
  reader = DEFAULT_READER,
  onCovering = () => {},
  onReader = () => {},
  link = () => '',
  report = null,
  scopeKeys = [],
  statuses = [],
  reportError = null,
  periodFrom = null,
  canEdit = false,
  onSaved = () => {},
  onView,
}: {
  /** The projects the tab is narrowed to, or every project where it is not. */
  projects: Project[];
  isScoped: boolean;
  /** The reader's own moment: the masthead's date and the period run from it. */
  now: Date;
  /** The period and the reader the toolbar shows. Two weeks and Client where
      left off. */
  covering?: Covering;
  /** The days the report covers, and the period as the fourth Covering choice
      is labelled where the address named two instants. Left off, the period is
      the last two weeks ending on `now`. */
  period?: { from: Date | null; to: Date } | null;
  datesName?: string | null;
  /** The period in words, as every section says it: "in these two weeks". */
  words?: string;
  reader?: Reader;
  onCovering?: (covering: Covering) => void;
  onReader?: (reader: Reader) => void;
  /** The address Copy link copies, read when it is pressed. */
  link?: () => string;
  /** What the report read answered, or null while it is on its way. */
  report?: AmbitionReport | null;
  /** The projects the tab is narrowed to, kept on the links the sheet draws. */
  scopeKeys?: string[];
  /** The board's columns, which say where each open epic stands. With none, no
      epic row is drawn. */
  statuses?: Status[];
  /** Why the read failed, said under the masthead; null while it has not. */
  reportError?: string | null;
  /** The first day of the period, or null where it has none. The note dialog says
      when a stored note falls before it. */
  periodFrom?: Date | null;
  /** Whether the caller may write the note: not a key. Team view is what draws it. */
  canEdit?: boolean;
  /** Called once the note is saved or cleared, so the report is read again. */
  onSaved?: () => void;
  onView: (mode: AmbitionsMode) => void;
}) {
  /* The project the note dialog is open for: null to pick one, nothing while shut. */
  const [editing, setEditing] = useState<{ projectId: number | null } | null>(null);
  const notes = reportNotes(report, projects);
  const days = period ?? coveringPeriod(now, covering);
  /* The last day the report covers is before today where the period has ended. */
  const past = isoDay(days.to) < isoDay(now);
  const writable = writableProjects(report, projects);

  return (
    <>
      <div className="hatch-page">
        <AmbitionsHeader mode="report" onView={onView} />

        <ReportToolbar
          covering={covering}
          reader={reader}
          onCovering={onCovering}
          onReader={onReader}
          link={link}
          datesName={datesName}
        />

        {past && <p className="hatch-ambition-report-past text-muted">{pastPeriodLine(reader)}</p>}

        <article className="hatch-ambition-report-sheet" aria-label="Progress report">
          <ReportMasthead projects={projects} isScoped={isScoped} day={past ? days.to : now} period={days} />
          <ReportSummary report={report} reader={reader} />
          <ReportNotes
            notes={notes}
            projects={projects}
            writable={writable}
            reader={reader}
            now={now}
            canEdit={canEdit}
            onEdit={(projectId) => setEditing({ projectId })}
          />
          <ReportFigures report={report} error={reportError} reader={reader} words={words} now={now} />
          {/* The offset the read was made at, so a day falls where the server cut it. */}
          <AmbitionLanes
            report={report}
            reader={reader}
            now={now}
            offsetMinutes={-now.getTimezoneOffset()}
            statuses={statuses}
          />
          <AmbitionCards
            report={report}
            reader={reader}
            now={now}
            offsetMinutes={-now.getTimezoneOffset()}
            statuses={statuses}
            scopeKeys={scopeKeys}
          />
          <ReportLanded
            report={report}
            reader={reader}
            now={now}
            offsetMinutes={-now.getTimezoneOffset()}
            statuses={statuses}
            words={words}
          />
          <ReportComingUp report={report} reader={reader} scopeKeys={scopeKeys} />
          <ReportDefinitions report={report} reader={reader} now={now} />
        </article>
      </div>
      {/* Outside the page: `.hatch-page > *` caps a child at the page's measure, and the dialog's
          backdrop covers the screen. */}
      <ReportNoteDialog
        open={editing !== null}
        projects={writable}
        projectId={editing?.projectId ?? null}
        from={periodFrom}
        now={now}
        onClose={() => setEditing(null)}
        onSaved={onSaved}
      />
    </>
  );
}

/** The head of the sheet: what the report is of, then the day it was read and
    the period it covers. */
function ReportMasthead({
  projects,
  isScoped,
  day,
  period,
}: {
  projects: Project[];
  isScoped: boolean;
  /** The day the masthead dates the report: today, or where the period ended
      before today, the day it ended in. */
  day: Date;
  period: { from: Date | null; to: Date };
}) {
  const { title, only } = reportTitle(projects, isScoped);
  const logoUrl = only && projectLogoUrl(only);

  return (
    <header className="hatch-ambition-report-masthead">
      <div className="hatch-ambition-report-about">
        <p className="hatch-ambition-report-kicker">Progress report</p>
        <h2 className="hatch-ambition-report-title">
          {only && logoUrl && (
            /* The heading says the name; the logo beside it adds nothing to hear. */
            <span className="hatch-ambition-report-logo" aria-hidden="true">
              <ProjectMark letters={only.key} color={only.color} logoUrl={logoUrl} size="lg" title={only.name} />
            </span>
          )}
          <span>{title}</span>
        </h2>
      </div>
      <div className="hatch-ambition-report-when">
        <time className="hatch-ambition-report-date" dateTime={isoDay(day)}>
          {reportDate(day)}
        </time>
        <p className="hatch-ambition-report-period">{coveringMasthead(period)}</p>
      </div>
    </header>
  );
}
