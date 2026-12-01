import { useState } from 'react';
import { getStatuses } from '../api/client';
import { AmbitionCards } from './AmbitionCards';
import { AmbitionLanes } from './AmbitionLanes';
import { AmbitionsHeader } from './AmbitionsHeader';
import { ReportComingUp } from './ReportComingUp';
import { ReportDefinitions } from './ReportDefinitions';
import { ReportFigures } from './ReportFigures';
import { ReportLanded } from './ReportLanded';
import { ReportMasthead } from './ReportMasthead';
import { ReportNotes } from './ReportNote';
import { ReportNoteDialog } from './ReportNoteDialog';
import { ReportScheduleDialog } from './ReportScheduleDialog';
import { ReportSummary } from './ReportSummary';
import { ReportToolbar } from './ReportToolbar';
import { isoDay, type AmbitionsMode } from '../lib/ambitionReport';
import { projectLogoUrl } from '../lib/projectLogo';
import { canEditNote, reportNotes, writableProjects } from '../lib/reportNote';
import {
  coveringPeriod,
  pastPeriodLine,
  DEFAULT_COVERING,
  DEFAULT_READER,
  reportLink,
  type Covering,
  type Reader,
} from '../lib/reportSettings';
import { reportPdfHref } from '../lib/reportPdf';
import { canSetSchedule } from '../lib/reportSchedule';
import { useAmbitionReportRead } from '../lib/useAmbitionReportRead';
import { useLoaded } from '../lib/useLoaded';
import { useMe } from '../lib/useMe';
import { useReportSettings } from '../lib/useReportSettings';
import { useScope } from '../lib/useScope';
import type { AmbitionReport, Project, Status } from '../types';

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

  const { report, error, reload } = useAmbitionReportRead(settings.range);
  const { me } = useMe();
  /* The columns say where each open epic stands. A read that fails or is still
     on its way leaves the epic rows out and the rest of the report as it is. */
  const columns = useLoaded<Status[]>(getStatuses);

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
      pdfHref={reportPdfHref({
        ids: scope.isScoped ? scope.ids : undefined,
        from: settings.range.from,
        to: settings.range.to,
        offsetMinutes: -settings.now.getTimezoneOffset(),
        reader: settings.reader,
      })}
      report={report}
      scopeKeys={scope.keys}
      statuses={columns.data ?? undefined}
      reportError={error}
      periodFrom={settings.period.from}
      canEdit={canEditNote(me)}
      canSchedule={canSetSchedule(me)}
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
  pdfHref = '',
  report = null,
  scopeKeys = [],
  statuses = [],
  reportError = null,
  periodFrom = null,
  canEdit = false,
  canSchedule = false,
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
  /** The address of the file the two Download PDF presses fetch. */
  pdfHref?: string;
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
  /** Whether the caller may set a report schedule. Only then does Share name the dialog. */
  canSchedule?: boolean;
  /** Called once the note is saved or cleared, so the report is read again. */
  onSaved?: () => void;
  onView: (mode: AmbitionsMode) => void;
}) {
  /* The project the note dialog is open for: null to pick one, nothing while shut. */
  const [editing, setEditing] = useState<{ projectId: number | null } | null>(null);
  /* Whether the schedule dialog is open. */
  const [scheduling, setScheduling] = useState(false);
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
          pdfHref={pdfHref}
          datesName={datesName}
          onSchedule={canSchedule ? () => setScheduling(true) : undefined}
        />

        {past && <p className="hatch-ambition-report-past text-muted">{pastPeriodLine(reader)}</p>}

        <article className="hatch-ambition-report-sheet" aria-label="Progress report">
          <ReportMasthead
            projects={projects.map((project) => ({ ...project, logoUrl: projectLogoUrl(project) }))}
            isScoped={isScoped}
            day={past ? days.to : now}
            period={days}
          />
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
      {canSchedule && (
        <ReportScheduleDialog
          open={scheduling}
          projects={projects}
          isScoped={isScoped}
          now={now}
          onClose={() => {
            setScheduling(false);
            /* The menu item that opened the dialog is hidden again, so the dialog's own return of focus has
               nowhere to go: Share is where focus belongs. After the commit, so the dialog is gone. */
            window.setTimeout(
              () => document.querySelector<HTMLElement>('.hatch-ambition-report-share .hatch-menu__trigger')?.focus(),
              0,
            );
          }}
        />
      )}
    </>
  );
}
