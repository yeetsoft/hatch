import {
  boardReadLine,
  HOW_TO_READ,
  paperDefinitions,
  PREPARED_WITH,
  reportDefinitions,
} from '../lib/reportDefinitions';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionReport } from '../types';

/**
 * The last section on the report's sheet: three definitions in the words of the
 * reader the report is written for, then when the board was read, then
 * "Prepared with Hatch". On paper the last line is left out: the printer's footer
 * carries it on every sheet, and a second copy would cost the first page a line.
 *
 * It is drawn from the read the report already made and makes no call of its
 * own, so pressing Client or Team draws other words and fetches nothing. The
 * time is the read's own `readAt`, in the reader's time zone, not the moment the
 * page was opened: a report left open for a day still says when its figures
 * were read. It draws nothing where the figures draw no cell - while the read is
 * on its way, after it failed, or with no ambition counted - since a definition
 * of a figure that is not there is noise. The print view carries the first two
 * definitions only.
 */
export function ReportDefinitions({
  report,
  reader,
  now,
  paper = false,
}: {
  report: AmbitionReport | null;
  reader: Reader;
  now: Date;
  paper?: boolean;
}) {
  if (report === null || report.ambitions.length === 0) return null;

  const read = boardReadLine(report.readAt, now);

  return (
    <section className="hatch-ambition-report-definitions" aria-label={HOW_TO_READ}>
      <h3 className="hatch-ambition-report-definitions__heading">{HOW_TO_READ}</h3>
      <dl className="hatch-ambition-report-definitions__list">
        {(paper ? paperDefinitions : reportDefinitions)(reader).map(({ term, text }) => (
          <div key={term} className="hatch-ambition-report-definitions__item">
            <dt>{`${term}.`}</dt>
            <dd>{text}</dd>
          </div>
        ))}
      </dl>
      {read !== null && (
        <p className="hatch-ambition-report-definitions__foot">
          <time dateTime={report.readAt}>{read}</time>
        </p>
      )}
      {!paper && <p className="hatch-ambition-report-definitions__foot">{PREPARED_WITH}</p>}
    </section>
  );
}
