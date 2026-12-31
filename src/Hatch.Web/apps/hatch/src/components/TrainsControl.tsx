import { useContext, useImperativeHandle, useMemo, useState } from 'react';
import type { Ref } from 'react';
import { chooseDriver, clearDriver, putRunnerBack, restartTrain, setRunnerAside } from '../api/client';
import { AttentionContext } from '../lib/useAttentionContext';
import { standingWords } from '../lib/trains';
import { useParkedCards } from '../lib/useParkedCards';
import { useTrains } from '../lib/useTrains';
import { TrainGlyph } from './TrainGlyph';
import { TrainsModal } from './TrainsModal';
import type { TrainPresses } from './TrainsPresses';
import type { IssueCard, Project } from '../types';

/** What the board holds on to, to open the dialog without the button. */
export interface TrainsHandle {
  /** Opens the dialog; with a project's key, at that project's line. */
  open: (project?: string) => void;
}

/**
 * The button and its dialog, and the one place they meet - `QueueControl`'s shape, for the merge trains.
 * Owns `useTrains(open)` and whether the dialog is open: the trains are read while it is open, every few
 * seconds, and not at all while it is closed.
 */
export function TrainsControl({
  projects,
  cards = [],
  parkedElsewhere = false,
  onTake = () => {},
  handle,
  bare = false,
}: {
  /** The page's own projects by key, for each line's name and colour. */
  projects: ReadonlyMap<string, Project>;
  /** The board's own cards, for a panel's "Show it on the board". */
  cards?: readonly IssueCard[];
  /** Some parked tickets are not among `cards`: the rows' are read while the dialog is open. */
  parkedElsewhere?: boolean;
  onTake?: (card: IssueCard) => void;
  /** The console's way in, and the arrival from another page's `>trains`. */
  handle?: Ref<TrainsHandle>;
  /** Draws only the dialog. The phone keeps its button in the Filters section (`TrainsButton`), which is hidden
      while closed, and `Modal` is not portalled: a dialog drawn in there would never show. */
  bare?: boolean;
}) {
  const [open, setOpen] = useState(false);
  /** The project whose line the dialog was opened at, for this opening alone. */
  const [at, setAt] = useState<string | null>(null);
  const { read, readAt, failedAt, error, everySeconds, retry } = useTrains(open);
  const shown = useParkedCards(
    cards,
    open && parkedElsewhere
      ? (read?.trains ?? []).flatMap((train) =>
          [...train.approved, ...train.review, ...(train.parked ?? [])].map((row) => row.key),
        )
      : [],
  );

  useImperativeHandle(handle, () => ({
    open: (project) => {
      setAt(project ?? null);
      setOpen(true);
    },
  }));

  const close = () => {
    setOpen(false);
    setAt(null);
  };

  /* After any press, settled or refused, the dialog reads again at once. A refusal still reaches the press that asked. */
  const presses = useMemo<TrainPresses>(() => {
    const then = async (call: () => Promise<unknown>) => {
      try {
        await call();
      } finally {
        await retry();
      }
    };
    return {
      restart: (project) => then(() => restartTrain(project)),
      setAside: (project, runner) => then(() => setRunnerAside(project, runner)),
      putBack: (project, runner) => then(() => putRunnerBack(project, runner)),
      choose: (project, runner) => then(() => chooseDriver(project, runner)),
      clear: (project) => then(() => clearDriver(project)),
    };
  }, [retry]);

  return (
    <>
      {!bare && (
        <TrainsButton
          onOpen={() => {
            setAt(null);
            setOpen(true);
          }}
        />
      )}
      <TrainsModal
        open={open}
        onClose={close}
        read={read}
        readAt={readAt}
        failedAt={failedAt}
        error={error}
        everySeconds={everySeconds}
        onRetry={retry}
        projects={projects}
        at={at}
        cards={shown}
        onTake={onTake}
        presses={presses}
      />
    </>
  );
}

/** The label the button wears as its tooltip and its name for a screen reader. */
export const TRAINS_LABEL = 'Open the merge trains - what merges next in each project, and who drives it';

/** The glyph button alone. `named` writes "Merge trains" beside the glyph, for a phone, which has no hover to
    show the tooltip. It wears a red pip while any train stands, and then says how many in its tooltip and its
    name for a screen reader: the pip is never the only sign. It reads the attention context directly, since the
    button is also drawn where there is no provider, and there it has nothing to say. */
export function TrainsButton({ onOpen, named = false }: { onOpen: () => void; named?: boolean }) {
  const standing = useContext(AttentionContext)?.attention?.standingTrains?.length ?? 0;
  const label = standing > 0 ? `${TRAINS_LABEL} - ${standingWords(standing)}` : TRAINS_LABEL;

  return (
    <button
      type="button"
      className="hatch-trains-control"
      aria-haspopup="dialog"
      title={label}
      aria-label={label}
      onClick={onOpen}
    >
      <span className="hatch-trains-mark">
        <TrainGlyph className="hatch-trains-glyph" />
        {standing > 0 && <span className="hatch-trains-pip" aria-hidden="true" />}
      </span>
      {named && <span className="hatch-control-name">Merge trains</span>}
    </button>
  );
}
