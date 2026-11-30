import { useEffect, useState } from 'react';
import { applyChoice, useTheme } from '@hatch/ui';
import paperCss from '../paper.css?inline';
import { getStatuses } from '../api/client';
import { AmbitionCards } from '../components/AmbitionCards';
import { AmbitionLanes } from '../components/AmbitionLanes';
import { ReportComingUp } from '../components/ReportComingUp';
import { ReportDefinitions } from '../components/ReportDefinitions';
import { ReportFigures } from '../components/ReportFigures';
import { ReportLanded } from '../components/ReportLanded';
import { ReportMasthead } from '../components/ReportMasthead';
import { ReportNotes } from '../components/ReportNote';
import { ReportSummary } from '../components/ReportSummary';
import { isoDay } from '../lib/ambitionReport';
import { projectLogoUrl } from '../lib/projectLogo';
import { readInjected, type PrintedReport } from '../lib/printedReport';
import { failedFigures, LOADING } from '../lib/reportFigures';
import { reportNotes } from '../lib/reportNote';
import { coveringPeriod, coveringWords } from '../lib/reportSettings';
import { useAmbitionReportRead } from '../lib/useAmbitionReportRead';
import { useLoaded } from '../lib/useLoaded';
import { useReadyMark } from '../lib/useReadyMark';
import { useReportSettings } from '../lib/useReportSettings';
import { ScopeProvider, useScope } from '../lib/useScope';
import type { Status } from '../types';

/**
 * `/ambitions/print`: the progress report laid out for Letter paper, which is
 * what the PDF prints. It takes Report mode's address - `scope`, `covering` or
 * the dates `from` and `to`, and `for` - and draws Report mode's own
 * components, with none of the app's chrome.
 *
 * A report put on the window is drawn as it is and nothing is read. With none,
 * the page reads what Report mode reads, as the signed-in person.
 */
export function AmbitionsPrintPage() {
  useLightPage();
  const [injected] = useState(readInjected);

  return (
    <>
      {/* In the page rather than the bundle's stylesheet: its `@page` and its
          rules on the document must not reach any other screen's printing. */}
      <style>{paperCss}</style>
      {injected ? (
        <PrintedSheet data={injected} />
      ) : (
        <ScopeProvider>
          <ReadSheet />
        </ScopeProvider>
      )}
    </>
  );
}

/** Paper is light, whatever theme this browser has chosen. Nothing is stored, and
    the choice goes back on the document when the page is left. */
function useLightPage() {
  const { choice, resolved, palette } = useTheme();

  /* A passive effect, so it runs after the provider's own layout effect has
     written the choice, and again each time that one does. */
  useEffect(() => {
    document.documentElement.setAttribute('data-theme', 'light');

    return () => applyChoice(choice);
  }, [choice, resolved, palette]);
}

/** The sheet from Report mode's reads, once all of them have landed. */
function ReadSheet() {
  const scope = useScope();
  const settings = useReportSettings();
  const { report, error } = useAmbitionReportRead(settings.range);
  /* A read that fails leaves the open epics' columns unsaid, as in Report mode. */
  const columns = useLoaded<Status[]>(getStatuses);

  if (error !== null) return <p className="hatch-paper__message text-danger">{failedFigures(error)}</p>;
  if (!scope.loaded || report === null || (columns.data === null && columns.error === null)) {
    return <p className="hatch-paper__message text-muted">{LOADING}</p>;
  }

  return (
    <PrintedSheet
      data={{
        report,
        statuses: columns.data ?? [],
        projects: scope.projects.map((project) => ({
          key: project.key,
          name: project.name,
          color: project.color,
          logo: projectLogoUrl(project),
        })),
        isScoped: scope.isScoped,
        scopeKeys: scope.keys,
        covering: settings.covering,
        dates: settings.dates && { from: settings.dates.from.toISOString(), to: settings.dates.to.toISOString() },
        reader: settings.reader,
        written: settings.now.toISOString(),
        offsetMinutes: -settings.now.getTimezoneOffset(),
      }}
    />
  );
}

/**
 * The report on paper, drawn from one object. The first page holds what a reader
 * needs without turning over: the masthead, the summary, the note, the figures,
 * the chart with no open-epic row, what shipped and what the words mean. The
 * second starts on a new sheet: the cards, every story that landed and what is
 * coming up. It carries `data-ready` once all of it has drawn.
 */
export function PrintedSheet({ data }: { data: PrintedReport }) {
  const { report, statuses, projects, isScoped, scopeKeys, covering, reader, offsetMinutes } = data;
  const now = new Date(data.written);
  const dates = data.dates ? { from: new Date(data.dates.from), to: new Date(data.dates.to) } : null;
  /* The period, its words and the day the masthead gives, as Report mode makes them. */
  const period = coveringPeriod(now, covering, dates);
  const words = coveringWords(period);
  const day = isoDay(period.to) < isoDay(now) ? period.to : now;
  const [sheet, ready] = useReadyMark();

  return (
    <article
      className="hatch-ambition-report-sheet hatch-paper"
      aria-label="Progress report"
      data-ready={ready ? 'true' : undefined}
      ref={sheet}
    >
      <div className="hatch-paper__page">
        <ReportMasthead
          projects={projects.map(({ logo, ...project }) => ({ ...project, logoUrl: logo }))}
          isScoped={isScoped}
          day={day}
          period={period}
        />
        <ReportSummary report={report} reader={reader} />
        <ReportNotes
          notes={reportNotes(report, projects)}
          projects={projects}
          reader={reader}
          now={now}
          canEdit={false}
        />
        <ReportFigures report={report} error={null} reader={reader} words={words} now={now} />
        {/* With no columns the chart draws no open-epic row: the cards say what is open. */}
        <AmbitionLanes report={report} reader={reader} now={now} offsetMinutes={offsetMinutes} statuses={[]} paper />
        <ReportLanded
          report={report}
          reader={reader}
          now={now}
          offsetMinutes={offsetMinutes}
          statuses={statuses}
          words={words}
          part="shipped"
        />
        <ReportDefinitions report={report} reader={reader} now={now} paper />
      </div>
      {/* Empty for a report with nothing for it, and then it takes no page. */}
      <div className="hatch-paper__page hatch-paper__page--next">
        <AmbitionCards
          report={report}
          reader={reader}
          now={now}
          offsetMinutes={offsetMinutes}
          statuses={statuses}
          scopeKeys={scopeKeys}
          paper
        />
        <ReportLanded
          report={report}
          reader={reader}
          now={now}
          offsetMinutes={offsetMinutes}
          statuses={statuses}
          words={words}
          part="stories"
        />
        <ReportComingUp report={report} reader={reader} paper />
      </div>
    </article>
  );
}
