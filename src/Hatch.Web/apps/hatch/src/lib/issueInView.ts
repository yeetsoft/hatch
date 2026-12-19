/* Which issue the console's Status commands act on, and which one the
   Assistant panel offers to ask about.

   The one in view: the page's own issue if the page is one, else the board's
   peeked card, else the card that had keyboard focus when `/` was pressed. The
   order is the order of what the person is looking at most closely - a peek is
   a dialog over the board, and a dialog is where their attention is. Pure and
   tested in node; ConsoleProvider reads the pages' own facts and a sticky
   focus listener, and only asks this which one wins. */

export interface InView {
  /** The issue page's own key; null on any other page. */
  pageKey: string | null;
  /** The card the board's peek is open on, or null. */
  peekedKey: string | null;
  /** The card that had focus when the console opened, or null. */
  focusedKey: string | null;
}

/** The issue the person is looking at, or null where none is. */
export function issueInView({ pageKey, peekedKey, focusedKey }: InView): string | null {
  return pageKey ?? peekedKey ?? focusedKey ?? null;
}

/** Anything with `closest` and, on what it finds, `getAttribute` - an Element,
    or a fake in a node test with no DOM. */
export interface Closest {
  closest: (selector: string) => { getAttribute: (name: string) => string | null } | null;
}

/** The key of the issue card the element is, or is inside; null for nothing,
    or for anything that is not a card. The selector takes only a real card -
    `.hatch-card` or `.hatch-card-face` - never the generic `[data-issue-key]`
    alone, which also matches an inline issue-key link a rendered answer
    carries (lib/linkIssueKeys.ts), inside a comment or the Assistant's own
    chat log; a link having focus is not a card having focus. */
export function focusedIssueKey(el: Closest | null | undefined): string | null {
  return (
    el?.closest('.hatch-card[data-issue-key], .hatch-card-face[data-issue-key]')?.getAttribute('data-issue-key') ??
    null
  );
}
