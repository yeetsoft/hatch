import { CapabilityBar } from './AmbitionHeader';
import { failedFigures, LOADING, NO_AMBITION, reportCells } from '../lib/reportFigures';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionReport } from '../types';

/**
 * The figures under the report's masthead, drawn from props: four cells in a
 * row, and a fifth in Team view that says what it cost.
 *
 * Every number is the server's, from one read of `GET /api/ambitions/report`;
 * `lib/reportFigures` only says them, in the words of the reader the report is
 * written for. `report` is null while the read is on its way, and `error` says
 * why it never arrived - the masthead above draws either way, so this is the
 * part that changes. A report with no ambition draws one sentence and no cell.
 */
export function ReportFigures({
  report,
  error,
  reader,
  words,
  now,
}: {
  report: AmbitionReport | null;
  error: string | null;
  reader: Reader;
  /** The period's words: "in these two weeks". */
  words: string;
  now: Date;
}) {
  if (error !== null) return <p className="hatch-ambition-report-message text-danger">{failedFigures(error)}</p>;
  if (report === null) return <p className="hatch-ambition-report-message text-muted">{LOADING}</p>;

  const cells = reportCells(report, reader, words, now);
  if (cells === null) return <p className="hatch-ambition-report-message text-muted">{NO_AMBITION}</p>;

  const { delivered, inProgress, shipped, next, spent } = cells;

  return (
    <div
      className={`hatch-ambition-report-figures${spent ? ' hatch-ambition-report-figures--team' : ''}`}
      aria-label="Figures"
      role="group"
    >
      <section className="hatch-ambition-report-cell">
        <h3 className="hatch-ambition-report-cell__label">{delivered.label}</h3>
        <p className="hatch-ambition-report-cell__figure">{delivered.figure}</p>
        <CapabilityBar counts={report.totals.capabilities} reader={reader} listAll />
        <p className="hatch-ambition-report-cell__under">{delivered.change}</p>
      </section>

      <section className="hatch-ambition-report-cell">
        <h3 className="hatch-ambition-report-cell__label">{inProgress.label}</h3>
        <p className="hatch-ambition-report-cell__figure">{inProgress.figure}</p>
        <p className="hatch-ambition-report-cell__under">{inProgress.under}</p>
      </section>

      <section className="hatch-ambition-report-cell">
        <h3 className="hatch-ambition-report-cell__label">{shipped.label}</h3>
        <p className="hatch-ambition-report-cell__figure">{shipped.figure}</p>
        <p className="hatch-ambition-report-cell__under">{shipped.under}</p>
      </section>

      <section className="hatch-ambition-report-cell">
        <h3 className="hatch-ambition-report-cell__label">{next.label}</h3>
        <p className="hatch-ambition-report-cell__figure hatch-ambition-report-cell__figure--text">
          {next.figure}
          {next.key && <span className="hatch-ambition-report-cell__key"> {next.key}</span>}
        </p>
        {next.under && <p className="hatch-ambition-report-cell__under">{next.under}</p>}
      </section>

      {spent && (
        <section className="hatch-ambition-report-cell hatch-ambition-report-cell--spent">
          <h3 className="hatch-ambition-report-cell__label">{spent.label}</h3>
          <p className="hatch-ambition-report-cell__figure">{spent.figure}</p>
          {spent.notes.map((note) => (
            <p key={note} className="hatch-ambition-report-cell__under">
              {note}
            </p>
          ))}
        </section>
      )}
    </div>
  );
}
