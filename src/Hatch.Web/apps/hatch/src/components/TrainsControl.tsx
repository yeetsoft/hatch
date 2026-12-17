import { useImperativeHandle, useMemo, useState } from 'react';
import type { Ref } from 'react';
import { chooseDriver, clearDriver, putRunnerBack, restartTrain, setRunnerAside } from '../api/client';
import { useTrains } from '../lib/useTrains';
import { TrainGlyph } from './TrainGlyph';
import { TrainsModal } from './TrainsModal';
import type { TrainPresses } from './TrainsPresses';
import type { IssueCard, Project } from '../types';

/** What the board holds on to, to open the dialog without the button. */
export interface TrainsHandle {
  open: () => void;
}

/**
 * The button and its dialog, and the one place they meet - `QueueControl`'s shape, for the merge trains.
 * Owns `useTrains(open)` and whether the dialog is open: the trains are read while it is open, every few
 * seconds, and not at all while it is closed.
 */
export function TrainsControl({
  projects,
  cards = [],
  onTake = () => {},
  handle,
  bare = false,
}: {
  /** The page's own projects by key, for each line's name and colour. */
  projects: ReadonlyMap<string, Project>;
  /** The board's own cards, for a panel's "Show it on the board". */
  cards?: readonly IssueCard[];
  onTake?: (card: IssueCard) => void;
  /** The console's way in, and the arrival from another page's `>trains`. */
  handle?: Ref<TrainsHandle>;
  /** Draws only the dialog. The phone keeps its button in the Filters section (`TrainsButton`), which is hidden
      while closed, and `Modal` is not portalled: a dialog drawn in there would never show. */
  bare?: boolean;
}) {
  const [open, setOpen] = useState(false);
  const { read, readAt, failedAt, error, everySeconds, retry } = useTrains(open);

  useImperativeHandle(handle, () => ({ open: () => setOpen(true) }));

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
      {!bare && <TrainsButton onOpen={() => setOpen(true)} />}
      <TrainsModal
        open={open}
        onClose={() => setOpen(false)}
        read={read}
        readAt={readAt}
        failedAt={failedAt}
        error={error}
        everySeconds={everySeconds}
        onRetry={retry}
        projects={projects}
        cards={cards}
        onTake={onTake}
        presses={presses}
      />
    </>
  );
}

/** The label the button wears as its tooltip and its name for a screen reader. */
export const TRAINS_LABEL = 'Open the merge trains - what merges next in each project, and who drives it';

/** The glyph button alone. `named` writes "Merge trains" beside the glyph, for a phone, which has no hover to
    show the tooltip. */
export function TrainsButton({ onOpen, named = false }: { onOpen: () => void; named?: boolean }) {
  return (
    <button
      type="button"
      className="hatch-trains-control"
      aria-haspopup="dialog"
      title={TRAINS_LABEL}
      aria-label={TRAINS_LABEL}
      onClick={onOpen}
    >
      <TrainGlyph className="hatch-trains-glyph" />
      {named && <span className="hatch-control-name">Merge trains</span>}
    </button>
  );
}
