import { useImperativeHandle, useState } from 'react';
import type { Ref } from 'react';
import { useParkedCards } from '../lib/useParkedCards';
import { useQueue } from '../lib/useQueue';
import { QueueModal } from './QueueModal';
import type { IssueCard, Runner } from '../types';

/** What the board holds on to, to open the modal without the button. */
export interface QueueHandle {
  open: () => void;
}

/**
 * The button and its modal, and the one place they meet - `NavUtilization`'s
 * shape, for the queue instead of the battery. Owns `useQueue()` and whether
 * the modal is open, so the board mounts one element and knows nothing about
 * either piece of state.
 *
 * The queue is read on open, not on mount and not on a timer: the board
 * behind this already polls every 30s, and a queue nobody has asked to see
 * is a request for nothing. The runners are the page's own read, handed in -
 * the Go to Work button needs them whether or not this modal is open.
 */
export function QueueControl({
  cards,
  parkedElsewhere = false,
  runners,
  onTake,
  handle,
  bare = false,
  onOpenTrains,
}: {
  cards: readonly IssueCard[];
  /** Some parked tickets are not among `cards`: the rows' are read while the modal is open. */
  parkedElsewhere?: boolean;
  runners: Runner[] | null;
  onTake: (card: IssueCard) => void;
  /** The console's way in, and the arrival from another page's `>queue`. */
  handle?: Ref<QueueHandle>;
  /** Draws only the modal. The phone keeps its button in the Filters section
      (`QueueButton`), which is hidden while closed, and `Modal` is not
      portalled: a dialog drawn in there would never show. */
  bare?: boolean;
  /** Opens the merge trains dialog, for the link in the queue's footer. */
  onOpenTrains?: () => void;
}) {
  const { status, queue, acts, error, runner, load, choose } = useQueue();
  const [open, setOpen] = useState(false);
  const shown = useParkedCards(cards, open && parkedElsewhere ? queue.map((entry) => entry.issue.key) : []);

  const openQueue = () => {
    setOpen(true);
    void load();
  };
  useImperativeHandle(handle, () => ({ open: openQueue }));

  return (
    <>
      {!bare && <QueueButton onOpen={openQueue} />}
      <QueueModal
        open={open}
        onClose={() => setOpen(false)}
        status={status}
        queue={queue}
        acts={acts}
        error={error}
        runner={runner}
        runners={runners}
        onChoose={choose}
        onRefresh={load}
        cards={shown}
        onTake={onTake}
        onOpenTrains={onOpenTrains}
      />
    </>
  );
}

/** The glyph button alone. `named` writes "Work queue" beside the glyph, for
    a phone, which has no hover to show the tooltip. */
export function QueueButton({ onOpen, named = false }: { onOpen: () => void; named?: boolean }) {
  const label = 'Open the work queue - the order the dispatcher would take the board in';
  return (
    <button
      type="button"
      className="hatch-queue-control"
      aria-haspopup="dialog"
      title={label}
      aria-label={label}
      onClick={onOpen}
    >
      <svg className="hatch-queue-glyph" viewBox="0 0 24 24" aria-hidden="true" focusable="false">
        <rect x="3" y="5" width="18" height="2" rx="1" />
        <rect x="3" y="11" width="14" height="2" rx="1" />
        <rect x="3" y="17" width="10" height="2" rx="1" />
      </svg>
      {named && <span className="hatch-control-name">Work queue</span>}
    </button>
  );
}
