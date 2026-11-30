import { ProjectMark } from '@hatch/ui';
import { isoDay, reportDate, reportTitle } from '../lib/ambitionReport';
import { coveringMasthead } from '../lib/reportSettings';

/** What the masthead says of a project. */
export interface MastheadProject {
  key: string;
  name: string;
  color: string | null;
  /** What the logo's `<img>` reads, or null for a project with none. */
  logoUrl: string | null;
}

/** The head of the report's sheet: what the report is of, then the day it was
    read and the period it covers. */
export function ReportMasthead({
  projects,
  isScoped,
  day,
  period,
}: {
  projects: MastheadProject[];
  isScoped: boolean;
  /** The day the masthead dates the report: today, or where the period ended
      before today, the day it ended in. */
  day: Date;
  period: { from: Date | null; to: Date };
}) {
  const { title, only } = reportTitle(projects, isScoped);

  return (
    <header className="hatch-ambition-report-masthead">
      <div className="hatch-ambition-report-about">
        <p className="hatch-ambition-report-kicker">Progress report</p>
        <h2 className="hatch-ambition-report-title">
          {only && only.logoUrl && (
            /* The heading says the name; the logo beside it adds nothing to hear. */
            <span className="hatch-ambition-report-logo" aria-hidden="true">
              <ProjectMark letters={only.key} color={only.color} logoUrl={only.logoUrl} size="lg" title={only.name} />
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
