import { Menu, SegmentedControl, useCopyAnnounce } from '@hatch/ui';
import type { Covering, Reader } from '../lib/reportSettings';
import { useReportPdf } from '../lib/useReportPdf';

const PERIODS: readonly { value: Covering; label: string }[] = [
  { value: '2w', label: 'Last 2 weeks' },
  { value: '4w', label: 'Last 4 weeks' },
  { value: 'start', label: 'Since each ambition started' },
];

const READERS: readonly { value: Reader; label: string }[] = [
  { value: 'client', label: 'Client' },
  { value: 'team', label: 'Team' },
];

/** Whether `value` is one of the periods this toolbar offers, the named one
    included. */
const isCovering = (value: string): value is Covering =>
  value === 'dates' || PERIODS.some((period) => period.value === value);

/**
 * The row between the heading and the sheet in Report mode: Covering, Written
 * for, Share and Download PDF, in that order, wrapping as it must. Drawn from props, so it
 * renders without a router; the hook that holds the choices is the caller's.
 *
 * Download PDF is the row's last place, and a second press of the same link is in the Share
 * menu: one address, one "Preparing…", one refusal shown under the row for both.
 */
export function ReportToolbar({
  covering,
  reader,
  onCovering,
  onReader,
  link,
  pdfHref = '',
  datesName = null,
  onSchedule,
}: {
  covering: Covering;
  reader: Reader;
  onCovering: (covering: Covering) => void;
  onReader: (reader: Reader) => void;
  /** The address Copy link copies, read when it is pressed. */
  link: () => string;
  /** The address of the file for the scope, the period and the words on screen: where both
      Download PDF presses point. */
  pdfHref?: string;
  /** The period an address named by two instants, as the fourth choice reads it
      ("2 – 15 January"). Where there is none the choice is not drawn. */
  datesName?: string | null;
  /** Opens the schedule dialog. Given only for a person who may set a schedule; where it is left
      off the Share menu does not name it. */
  onSchedule?: () => void;
}) {
  const { message, copy } = useCopyAnnounce();
  const pdf = useReportPdf(pdfHref);
  const pdfLabel = pdf.preparing ? 'Preparing…' : 'Download PDF';
  const pdfLink = {
    href: pdfHref,
    download: '',
    onClick: pdf.onPress,
    'aria-disabled': pdf.preparing ? (true as const) : undefined,
  };

  return (
    <div className="hatch-ambition-report-toolbar">
      <label className="hatch-ambition-report-control">
        <span className="hatch-ambition-report-control__label">Covering</span>
        <select
          value={covering}
          onChange={(event) => {
            const next = event.target.value;
            if (isCovering(next)) onCovering(next);
          }}
        >
          {PERIODS.map((period) => (
            <option key={period.value} value={period.value}>
              {period.label}
            </option>
          ))}
          {datesName !== null && <option value="dates">{datesName}</option>}
        </select>
      </label>

      <div className="hatch-ambition-report-control">
        <span className="hatch-ambition-report-control__label" aria-hidden="true">
          Written for
        </span>
        <SegmentedControl label="Written for" options={READERS} value={reader} onSelect={onReader} />
      </div>

      <div className="hatch-ambition-report-control hatch-ambition-report-share">
        <Menu label="Share" hover={false} align="end">
          <Menu.Item
            as="button"
            type="button"
            onClick={() => copy(link(), 'Link copied', 'Could not copy the link')}
          >
            Copy link
          </Menu.Item>
          <Menu.Item as="a" className="hatch-ambition-report-pdf" {...pdfLink}>
            {pdfLabel}
          </Menu.Item>
          {onSchedule && (
            <Menu.Item as="button" type="button" onClick={onSchedule}>
              Post to Slack on a schedule…
            </Menu.Item>
          )}
        </Menu>
        <span className="hatch-ambition-report-share__status" role="status">
          {message}
        </span>
      </div>

      <div className="hatch-ambition-report-control">
        <a className="hatch-ambition-report-pdf hatch-ambition-report-pdf--toolbar" {...pdfLink}>
          {pdfLabel}
        </a>
      </div>

      {/* A line of its own, so the sentence never moves the presses. */}
      <span className="hatch-ambition-report-download__refusal" role="status">
        {pdf.refusal}
      </span>
    </div>
  );
}
