import { useEffect, useState, type ReactNode } from 'react';
import { Card } from '@hatch/ui';
import { readSectionStates, sectionOpens, writeSectionState } from '../lib/issueSections';

/**
 * The shape every collapsible section on the issue page shares: a `<Card>`
 * wrapping a `<details>` whose `<summary>` is the heading.
 *
 * `open` is held in its own state, seeded once from the stored choice (or the
 * default), rather than re-derived every render - the same reason
 * `PhoneColumn` (pages/BoardPage.tsx) holds its own: the issue page polls
 * (`mayRefresh`, lib/refresh.ts), and a poll landing while a section is open
 * must not re-close it.
 *
 * `<details>` rather than conditional rendering is deliberate: a closed
 * `<details>` keeps its children mounted, so collapsing the description
 * mid-edit and reopening it finds the draft still there. Do not replace this
 * with `{open && children}`.
 */
export function IssueSection({
  id,
  title,
  count,
  defaultOpen = true,
  className,
  highlight = false,
  domId,
  onOpened,
  children,
}: {
  /** The section's storage key - kebab-case, matching the row in the table
      this component was built off. */
  id: string;
  title: ReactNode;
  /** Drawn in parens after the title, the way History's event count already
      is. Undefined draws nothing. */
  count?: number;
  defaultOpen?: boolean;
  /** Added after `hatch-issue-section`. The ambition page's sections pass
      `hatch-ambition-section` so they share one gap under the heading. */
  className?: string;
  /** Draws the section as the highlighted one: Hatch's own text beside a
      person's (the Specification). */
  highlight?: boolean;
  /** An `id` on the `<details>`, for a page or a test that must find the
      section in the document. Most sections need none. */
  domId?: string;
  /** Called whenever the section is open - on mount where its stored choice is
      open, and again on each opening. For a section whose data is read only
      once somebody opens it; the caller keeps the function steady between
      renders, since a new one is called again. */
  onOpened?: () => void;
  children: ReactNode;
}) {
  const [open, setOpen] = useState(() => sectionOpens(readSectionStates(), id, defaultOpen));

  /* A section is remembered by its name, so a caller that changes the name
     (the description is folded under its own name once a Specification
     exists) must get that name's choice, not the old one's. Re-seeded while
     rendering, as IssuePeek resets on a key change. Not a `key` on the
     section: a remount would drop a description draft when the first
     Specification arrives on a poll. */
  const [seenId, setSeenId] = useState(id);
  if (seenId !== id) {
    setSeenId(id);
    setOpen(sectionOpens(readSectionStates(), id, defaultOpen));
  }

  useEffect(() => {
    if (open) onOpened?.();
  }, [open, onOpened]);

  const classes = ['hatch-issue-section', className, highlight ? 'hatch-issue-section--highlight' : '']
    .filter(Boolean)
    .join(' ');

  return (
    <Card>
      <details
        id={domId}
        className={classes}
        open={open}
        onToggle={(e) => {
          const next = e.currentTarget.open;
          setOpen(next);
          writeSectionState(id, next);
        }}
      >
        <summary className="hatch-section-title">
          {title}
          {count !== undefined && ` (${count})`}
        </summary>
        {children}
      </details>
    </Card>
  );
}
