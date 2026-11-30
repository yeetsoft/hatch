import { Menu, SegmentedControl, useCopyAnnounce } from '@hatch/ui';
import type { Covering, Reader } from '../lib/reportSettings';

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
 * for and Share, in that order, wrapping as it must. Drawn from props, so it
 * renders without a router; the hook that holds the choices is the caller's.
 *
 * Download PDF (HA-2862) goes after Share, in the row's last place.
 */
export function ReportToolbar({
  covering,
  reader,
  onCovering,
  onReader,
  link,
  datesName = null,
}: {
  covering: Covering;
  reader: Reader;
  onCovering: (covering: Covering) => void;
  onReader: (reader: Reader) => void;
  /** The address Copy link copies, read when it is pressed. */
  link: () => string;
  /** The period an address named by two instants, as the fourth choice reads it
      ("2 – 15 January"). Where there is none the choice is not drawn. */
  datesName?: string | null;
}) {
  const { message, copy } = useCopyAnnounce();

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
        </Menu>
        <span className="hatch-ambition-report-share__status" role="status">
          {message}
        </span>
      </div>
    </div>
  );
}
