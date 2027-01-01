import { Button } from '@hatch/ui';
import { splitAskedWords } from '../lib/splitAsked';
import type { SplitAskedFields } from '../lib/splitAsked';

/**
 * The mark on a card a person has asked a session to split. The title carries
 * the question, and the tab stop lets focus show it as hover does. Nothing
 * where the card is not marked.
 */
export function SplitAskedMark({ card }: { card: SplitAskedFields }) {
  const words = splitAskedWords(card);
  if (!words) return null;
  return (
    <span className="hatch-card-split-asked" title={words.hover} tabIndex={0}>
      <span aria-hidden="true">✂</span> {words.mark}
    </span>
  );
}

/**
 * What the ticket waits to be split at, who asked and how long ago, and the
 * press that takes it back. Nothing where it is not marked. `clamp` holds the
 * question to one line, for the peek.
 *
 * With no `onTakeBack` there is no press: marking is closed to a key, which
 * reads the words alone.
 */
export function SplitAskedLine({
  issue,
  clamp = false,
  onTakeBack,
  busy = false,
}: {
  issue: SplitAskedFields;
  clamp?: boolean;
  onTakeBack?: () => void;
  busy?: boolean;
}) {
  const words = splitAskedWords(issue);
  if (!words) return null;
  return (
    <div className="hatch-split-asked">
      <p className="hatch-split-asked-line">
        <span aria-hidden="true">✂</span> {words.lead}
        {words.question && (
          <>
            {' '}
            <span className={clamp ? 'hatch-parked-waits hatch-parked-waits-clamped' : 'hatch-parked-waits'}>{words.question}</span>
          </>
        )}
      </p>
      <p className="text-muted hatch-split-asked-by">{words.asked}</p>
      {words.held && <p className="text-muted hatch-split-asked-held">{words.held}</p>}
      {onTakeBack && (
        <Button disabled={busy} onClick={onTakeBack}>
          Take it back
        </Button>
      )}
    </div>
  );
}
