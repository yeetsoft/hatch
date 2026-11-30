import { summaryText } from '../lib/reportFigures';
import type { Reader } from '../lib/reportSettings';
import type { AmbitionReport } from '../types';

/**
 * The one paragraph under the masthead that says where the ambitions stand.
 *
 * The server composed it from the figures, in both wordings, with the same
 * read; this only picks the reader's. Pressing Client or Team therefore draws
 * another paragraph and fetches nothing. It draws nothing while the read is on
 * its way or where no ambition is counted - the figures' own sentence stands
 * alone then.
 */
export function ReportSummary({ report, reader }: { report: AmbitionReport | null; reader: Reader }) {
  const text = report === null ? null : summaryText(report, reader);
  if (text === null) return null;

  return <p className="hatch-ambition-report-summary">{text}</p>;
}
