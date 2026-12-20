import { useState } from 'react';
import { readInjectedFlow, type PrintedFlow } from '../lib/printedFlow';
import { useLightPage } from '../lib/useLightPage';
import { useReadyMark } from '../lib/useReadyMark';
import { CumulativeFlowBody } from './CumulativeFlowPage';

/**
 * `/flow/print`: the cumulative flow charts laid out to be photographed, with
 * none of the app's chrome. The charts are put on the window and drawn as they
 * are; nothing is read.
 */
export function FlowPrintPage() {
  useLightPage();
  const [data] = useState(readInjectedFlow);

  if (data === null) {
    return <p className="hatch-flow-print__message text-muted">No flow charts were given.</p>;
  }

  return <PrintedFlowSheet data={data} />;
}

/** Each chart under its heading, the columns' legend and colours the page's own.
    Marked ready once every chart has been painted from the width it measured. */
export function PrintedFlowSheet({ data }: { data: PrintedFlow }) {
  const [sheet, ready] = useReadyMark();
  const now = new Date(data.written);

  return (
    <main className="hatch-flow-print" aria-label="Flow charts" data-ready={ready ? 'true' : undefined} ref={sheet}>
      {data.charts.map(({ title, answer }, at) => (
        <section key={at}>
          <h2 className="hatch-flow-print__title">{title}</h2>
          <CumulativeFlowBody
            answer={answer}
            statuses={data.statuses}
            by="column"
            projects={[]}
            offsetMinutes={data.offsetMinutes}
            now={now}
            locale="en-US"
            onFrame={() => {}}
          />
        </section>
      ))}
    </main>
  );
}
