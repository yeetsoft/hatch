import { ProjectMark } from '@hatch/ui';
import { AmbitionsHeader } from './AmbitionsHeader';
import { ReportToolbar } from './ReportToolbar';
import { isoDay, reportDate, reportTitle, type AmbitionsMode } from '../lib/ambitionReport';
import { projectLogoUrl } from '../lib/projectLogo';
import {
  coveringMasthead,
  DEFAULT_COVERING,
  DEFAULT_READER,
  reportLink,
  type Covering,
  type Reader,
} from '../lib/reportSettings';
import { useReportSettings } from '../lib/useReportSettings';
import { useScope } from '../lib/useScope';
import type { Project } from '../types';

/**
 * The Ambitions page in Report mode. It reads nothing of its own - the
 * masthead's words come from the project list the scope already holds, and the
 * period and the reader from `useReportSettings` - and it records no visit:
 * reading the report is not looking at what changed.
 */
export function AmbitionsReport({ onView }: { onView: (mode: AmbitionsMode) => void }) {
  const scope = useScope();
  const settings = useReportSettings();

  /* Until the list lands the scope names nothing, and the title would read
     "Every project" for a moment. */
  if (!scope.loaded) return <p className="text-muted">Loading…</p>;

  return (
    <AmbitionReportBody
      projects={scope.projects}
      isScoped={scope.isScoped}
      now={settings.now}
      covering={settings.covering}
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
        )
      }
      onView={onView}
    />
  );
}

/** Report mode drawn from props: the heading with its switch, the toolbar, then
    the sheet. */
export function AmbitionReportBody({
  projects,
  isScoped,
  now,
  covering = DEFAULT_COVERING,
  reader = DEFAULT_READER,
  onCovering = () => {},
  onReader = () => {},
  link = () => '',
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
  reader?: Reader;
  onCovering?: (covering: Covering) => void;
  onReader?: (reader: Reader) => void;
  /** The address Copy link copies, read when it is pressed. */
  link?: () => string;
  onView: (mode: AmbitionsMode) => void;
}) {
  return (
    <div className="hatch-page">
      <AmbitionsHeader mode="report" onView={onView} />

      <ReportToolbar covering={covering} reader={reader} onCovering={onCovering} onReader={onReader} link={link} />

      <article className="hatch-ambition-report-sheet" aria-label="Progress report">
        <ReportMasthead projects={projects} isScoped={isScoped} now={now} covering={covering} />
      </article>
    </div>
  );
}

/** The head of the sheet: what the report is of, then the day it was read and
    the period it covers. */
function ReportMasthead({
  projects,
  isScoped,
  now,
  covering,
}: {
  projects: Project[];
  isScoped: boolean;
  now: Date;
  covering: Covering;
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
        <time className="hatch-ambition-report-date" dateTime={isoDay(now)}>
          {reportDate(now)}
        </time>
        <p className="hatch-ambition-report-period">{coveringMasthead(now, covering)}</p>
      </div>
    </header>
  );
}
