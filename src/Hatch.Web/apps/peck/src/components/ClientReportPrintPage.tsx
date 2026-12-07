import { useState } from 'react';
import paperCss from '../paper.css?inline';
import { clientReport } from '../lib/clientReport';
import { readInjected, type PrintedClientReport, type PrintedPeriod } from '../lib/printedClientReport';
import { periodWords, type Period } from '../lib/reportPeriod';
import { useReadyMark } from '../lib/useReadyMark';
import { ClientReport } from './ClientReport';

/** `data.period` as Peck's own `Period` names it: the extra `last` a week or month carries is ignored. */
function toPeriod(period: PrintedPeriod): Period {
  if (period.kind === 'week') return { kind: 'week', first: period.first };
  if (period.kind === 'month') return { kind: 'month', first: period.first };
  return { kind: 'range', first: period.first, last: period.last };
}

/**
 * `/peck/print/client-report`: the client's version of a list's report, laid out for Letter paper,
 * which is what the PDF prints. Drawn from the report put on the window before the page's own
 * script runs - there is no live read, since nobody is signed in behind the render.
 */
export function ClientReportPrintPage() {
  const [injected] = useState(readInjected);

  return (
    <>
      {/* In the page rather than the bundle's stylesheet: its @page and its rules on the document
          must not reach any other screen's printing. */}
      <style>{paperCss}</style>
      {injected && <PrintedSheet data={injected} />}
    </>
  );
}

/** The report on paper, drawn from one object. It carries `data-ready` once all of it has drawn. */
export function PrintedSheet({ data }: { data: PrintedClientReport }) {
  const now = new Date(data.readAt);
  const period = toPeriod(data.period);
  const answer = clientReport({ report: data.report, period, now, ownerName: data.ownerName ?? undefined, hours: data.hours });
  const [sheet, ready] = useReadyMark();

  return (
    <article
      className="peck-paper peck-client-print-sheet"
      data-look="day"
      aria-label="The client's version of the report"
      data-ready={ready ? 'true' : undefined}
      ref={sheet}
    >
      <header className="peck-client-print-masthead">
        <p className="peck-client-print-list-name">{data.listName}</p>
        <h1>{periodWords(period, now)}</h1>
      </header>
      <ClientReport answer={answer} listKey={data.listName} paper />
    </article>
  );
}
