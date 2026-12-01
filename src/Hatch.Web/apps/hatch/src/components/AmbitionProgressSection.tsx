import type { RefObject } from 'react';
import { Callout, useCallout } from '@hatch/ui';
import { Chip } from './AmbitionForecast';
import { AmbitionProgressChart } from './AmbitionProgressChart';
import { IssueSection } from './IssueSection';
import { fromImplementation } from '../lib/columns';
import { progressHeader, type ProgressHeader } from '../lib/ambitionForecast';
import type { AmbitionProgress, Issue, Status } from '../types';

/**
 * An ambition's likely finish, right under its header card: a chip saying how
 * far the likely finish moved over the last two weeks, one line saying when it
 * is likely done, or why there is no forecast, and under them the chart of
 * capabilities delivered over time.
 *
 * Drawn only for an ambition whose column is the implementation column or one
 * right of it - work has begun there, so a forecast means something. Every date
 * and figure is the read's; `lib/ambitionForecast`'s `progressHeader` words
 * the row, `lib/ambitionProgressChart` works out the chart, and this places
 * them. The read is `GET /api/ambitions/progress`, held by the page and
 * tolerant of failure, so the rest of the page draws either way.
 */
export function AmbitionProgressSection({
  issue,
  statuses,
  progress,
  error,
}: {
  issue: Issue;
  statuses: Status[];
  progress: AmbitionProgress | null;
  error: string | null;
}) {
  if (issue.type !== 'ambition' || !fromImplementation(statuses, issue.statusId)) return null;

  const offsetMinutes = -new Date().getTimezoneOffset();
  const header = progress && progressHeader(progress, offsetMinutes);

  return (
    <IssueSection id="ambition-progress" title="Progress" className="hatch-ambition-section">
      {error && <p className="text-danger">{error}</p>}
      {!error && !header && <p className="text-muted">Loading…</p>}
      {!error && header && (
        <div className="hatch-ambition-progress">
          <ChipWithPeriod header={header} />
          <p className="hatch-ambition-progress__line">{header.line}</p>
        </div>
      )}
      {!error && progress && <AmbitionProgressChart progress={progress} offsetMinutes={offsetMinutes} />}
    </IssueSection>
  );
}

/** The chip, which takes focus so its tooltip opens from a keyboard too: the
    period it compares with, and each day's capabilities added or removed in it.
    The chip's words are left to be read, and the tooltip is its description. */
function ChipWithPeriod({ header: { chip, period, changes } }: { header: ProgressHeader }) {
  const { id, open, anchorRef, describedBy, hover, focus } = useCallout();

  return (
    <>
      <span
        className="hatch-ambition-progress__chip"
        ref={anchorRef as RefObject<HTMLSpanElement>}
        tabIndex={0}
        aria-describedby={describedBy}
        {...hover}
        {...focus}
      >
        <Chip words={chip.words} tone={chip.tone} spoken />
      </span>
      <Callout id={id} anchor={anchorRef} open={open} heading={period}>
        {changes.map((line, i) => (
          <p key={i} className="hatch-ambition-card__tip-line">
            {line}
          </p>
        ))}
      </Callout>
    </>
  );
}
