import { Button } from '@hatch/ui';
import { useBarFold } from '../lib/useBarFold';
import { useNewIssue } from '../lib/useConsole';

/** The plus of the New issue button. */
function PlusGlyph() {
  return (
    <svg className="hatch-topbar-new-glyph" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <rect x="11" y="4" width="2" height="16" rx="1" />
      <rect x="4" y="11" width="16" height="2" rx="1" />
    </svg>
  );
}

/**
 * New issue, the first control of the top bar's right-hand group, on every page
 * and at every width: a plus and the word where the bar has room, the plus
 * alone where it does not.
 * It opens the same dialog `c` does - the board's own where the board is on
 * screen, else the console provider's over the page (see ConsoleProvider).
 */
export function NewIssueButton() {
  const newIssue = useNewIssue();
  const { newWord } = useBarFold();
  return (
    <Button
      variant="primary"
      className={`hatch-topbar-new${newWord ? '' : ' hatch-topbar-new--icon'}`}
      aria-label="New issue"
      title="New issue (c)"
      aria-keyshortcuts="c"
      onClick={newIssue}
    >
      <PlusGlyph />
      {newWord && <span className="hatch-topbar-new-word">New</span>}
    </Button>
  );
}
