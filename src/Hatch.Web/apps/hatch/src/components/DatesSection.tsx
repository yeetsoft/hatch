import type { ReactNode } from 'react';
import { datesHeading } from '../lib/datesHeading';

/**
 * The New issue dialog's two dates, under a heading that opens and closes them.
 *
 * Controlled, unlike `IssueSection`: that one remembers its state in local
 * storage, and a remembered "open" would break the rule that the dialog opens
 * with the dates folded. The dialog holds `open` and puts it back to folded on
 * a filing and on a close.
 *
 * A `<details>` rather than `{open && children}`, for the reason `IssueSection`
 * gives: a closed `<details>` keeps its children mounted, so folding the section
 * clears nothing. No key handler is added - a native `<summary>` already
 * toggles on Enter and Space, and a second handler would toggle twice.
 *
 * Folded with a date set, the heading line names the date and its day. Open,
 * the fields' own read-back says it, so the line is not drawn twice.
 */
export function DatesSection({
  open,
  onOpenChange,
  readyAt,
  dueAt,
  children,
}: {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  readyAt: string;
  dueAt: string;
  children: ReactNode;
}) {
  const set = datesHeading(readyAt, dueAt);

  return (
    <details className="hatch-dates" open={open} onToggle={(e) => onOpenChange(e.currentTarget.open)}>
      <summary className="hatch-section-title">
        Dates
        {!open && set && <span className="hatch-dates__set"> · {set}</span>}
      </summary>
      <div className="hatch-dates__body">{children}</div>
    </details>
  );
}
