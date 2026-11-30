import { useId } from 'react';
import { Link } from 'react-router-dom';
import { COMING_UP_HEADING, comingRuns } from '../lib/reportComingUp';
import type { Reader } from '../lib/reportSettings';
import { scopedPath } from '../lib/scope';
import type { AmbitionReport } from '../types';

/**
 * The section after the chart and the cards that says which ambitions come
 * next: those ready to start, then those being shaped.
 *
 * It names no date - an ambition that has not started has no pace to forecast
 * from. It draws nothing while the read is on its way or where there is nothing
 * to say, and it does not depend on any ambition running: the server fills the
 * list whether or not the period holds one. A title links to the ambition's own
 * page, keeping the tab's scope, and the Client view shows no key as text.
 *
 * On paper it is a short list: each title as plain words, with no count and no
 * summary.
 */
export function ReportComingUp({
  report,
  reader,
  scopeKeys = [],
  paper = false,
}: {
  report: AmbitionReport | null;
  reader: Reader;
  /** The projects the tab is narrowed to, kept on every link. */
  scopeKeys?: string[];
  paper?: boolean;
}) {
  const headingId = useId();
  const runs = report === null ? [] : comingRuns(report, reader);
  if (runs.length === 0) return null;

  return (
    <section className="hatch-ambition-coming" aria-labelledby={headingId}>
      <h3 className="hatch-ambition-coming__heading" id={headingId}>
        {COMING_UP_HEADING}
      </h3>
      {runs.map((run) => (
        <div className="hatch-ambition-coming__run" key={run.stage}>
          <h4 className="hatch-ambition-coming__run-heading">{run.heading}</h4>
          <ul className="hatch-ambition-coming__list">
            {run.items.map((item) => (
              <li className="hatch-ambition-coming__item" key={item.key}>
                <p className="hatch-ambition-coming__title">
                  {paper ? (
                    item.title
                  ) : (
                    <Link className="hatch-ambition-coming__link" to={scopedPath(`/issues/${item.key}`, scopeKeys)}>
                      {item.title}
                    </Link>
                  )}
                  {item.showKey && <span className="hatch-ambition-lane__key"> {item.key}</span>}
                  {!paper && item.count !== null && <span className="hatch-ambition-coming__count"> · {item.count}</span>}
                </p>
                {!paper && item.summary !== '' && <p className="hatch-ambition-coming__summary">{item.summary}</p>}
              </li>
            ))}
          </ul>
        </div>
      ))}
    </section>
  );
}
