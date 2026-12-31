import { createContext, useContext, useEffect, useRef } from 'react';
import type { CloseOffer } from './closeSubtree';
import type { FilterHandle } from './consoleCommands';
import type { PriorityOwn } from './priority';
import type { Issue, IssueCard, Project, Status } from '../types';

/**
 * A page that holds the board already, and so can hand the console its issues
 * without a read of its own - and knows what to do with the one that is taken.
 * Only the board is one today. Every other page has no host: the console lists
 * issues from the projects' numbers and the server's lookup, and opens the
 * issue's page.
 *
 * The context and its hook rather than the provider, in a file of their own, for
 * the reason lib/useIssueConfirmations.ts gives. The provider and the console it
 * draws are in components/ConsoleProvider.tsx.
 */
export interface ConsoleHost {
  /** Every issue the board holds, filtered or not - the console follows the
      tab's scope on its own. */
  cards: IssueCard[];
  statuses: Status[];
  /** The keys the board's filter lets through, for saying which rows are hidden. */
  visibleKeys: Set<string>;
  /** The board is mid-drag, and `/` must stay out of it. */
  paused: boolean;
  /** A row was taken. The console has closed and does not give focus back: the
      host is about to put it on the card. */
  onTake: (card: IssueCard) => void;
  /** A key the page holds no card for was taken. `otherwise` opens the issue's
      own page; a host that can bring the card up does that instead. Absent, the
      page is opened. */
  onTakeKey?: (key: string, otherwise: () => void) => void;
  /** Some parked tickets are not among `cards`, so whatever lists every issue
      reads them for itself. */
  missingParked?: boolean;
  /** Close the card's peek, as its own Close does. */
  closePeek: () => void;
  /** Open the work queue modal the board owns. */
  openQueue: () => void;
  /** Open the merge trains dialog the board owns. */
  openTrains: () => void;
  /** A card was filed in the New issue dialog, which the provider draws over
      every page. What the page does before the dialog's own next step, which may
      change the page: the board reveals a type its filter hides, and reloads. */
  onFiled: (created: Issue) => Promise<void>;
  /** The board's filter, for the commands that set it. */
  filters: FilterHandle;
}

export interface ConsoleControl {
  /** Offer the console this page's issues, or take the offer back. Stable, so a
      page that offers does not render again when the console does. */
  setHost: (host: ConsoleHost | null) => void;
  /** Let the console move issues for this page, or take the offer back. Stable. */
  setMoves: (moves: HeldMoves | null) => void;
  /** Open the New issue dialog the provider draws over whatever page this is.
      Stable. */
  newIssue: () => void;
}

export const ConsoleContext = createContext<ConsoleControl | null>(null);

/** The top bar's New issue button reaches the dialog through this. */
export function useNewIssue(): () => void {
  const held = useContext(ConsoleContext);
  if (!held) throw new Error('useNewIssue outside ConsoleProvider');
  return held.newIssue;
}

/** The issue in view right now: the page's own, else the board's own
    last-looked-at card. Null anywhere else, or with nothing looked at. On its
    own context, not ConsoleContext, so only what reads it - the Assistant
    panel - renders again when it changes. AssistantPanel and ConsoleProvider
    are always mounted together (App.tsx), so a plain default of null, with no
    throw, covers every real case. */
export const IssueInViewContext = createContext<string | null>(null);

/** What the Assistant panel's empty box reads to offer a question about the
    issue in view. */
export function useIssueInView(): string | null {
  return useContext(IssueInViewContext);
}

/**
 * Be the console's host while this page is on screen. `host` is null while the
 * page has no board to offer. The latest `onTake`, `onFiled`, `closePeek`, `openQueue`, `openTrains` and
 * `filters.onChange` are the ones called, so a page may pass new functions every
 * render without re-offering its cards.
 */
export function useConsoleHost(host: ConsoleHost | null): void {
  const held = useContext(ConsoleContext);
  if (!held) throw new Error('useConsoleHost outside ConsoleProvider');
  const { setHost } = held;

  const take = useRef<ConsoleHost['onTake'] | null>(null);
  const onTake = host?.onTake ?? null;
  const takeKey = useRef<ConsoleHost['onTakeKey'] | null>(null);
  const onTakeKey = host?.onTakeKey ?? null;
  const missingParked = host?.missingParked ?? false;
  const queue = useRef<ConsoleHost['openQueue'] | null>(null);
  const openQueue = host?.openQueue ?? null;
  const trains = useRef<ConsoleHost['openTrains'] | null>(null);
  const openTrains = host?.openTrains ?? null;
  const peek = useRef<ConsoleHost['closePeek'] | null>(null);
  const closePeek = host?.closePeek ?? null;
  useEffect(() => {
    take.current = onTake;
    takeKey.current = onTakeKey;
    queue.current = openQueue;
    trains.current = openTrains;
    peek.current = closePeek;
  }, [onTake, onTakeKey, openQueue, openTrains, closePeek]);

  const file = useRef<ConsoleHost['onFiled'] | null>(null);
  const onFiled = host?.onFiled ?? null;
  useEffect(() => {
    file.current = onFiled;
  }, [onFiled]);

  const change = useRef<FilterHandle['onChange'] | null>(null);
  const onChange = host?.filters.onChange ?? null;
  useEffect(() => {
    change.current = onChange;
  }, [onChange]);

  const cards = host?.cards;
  const statuses = host?.statuses;
  const visibleKeys = host?.visibleKeys;
  const paused = host?.paused;
  const filter = host?.filters.filter;
  const projects = host?.filters.projects;

  useEffect(() => {
    if (!cards || !statuses || !visibleKeys || paused === undefined || !filter || !projects) {
      setHost(null);
      return;
    }
    setHost({
      cards,
      statuses,
      visibleKeys,
      paused,
      onTake: (card) => take.current?.(card),
      onTakeKey: (key, otherwise) => (takeKey.current ? takeKey.current(key, otherwise) : otherwise()),
      missingParked,
      onFiled: (created) => file.current?.(created) ?? Promise.resolve(),
      closePeek: () => peek.current?.(),
      openQueue: () => queue.current?.(),
      openTrains: () => trains.current?.(),
      filters: { filter, projects, onChange: (next) => change.current?.(next) },
    });
  }, [setHost, cards, statuses, visibleKeys, paused, filter, projects, missingParked]);

  useEffect(() => () => setHost(null), [setHost]);
}

/** How a move came out. `asked` means a dialog took over - a full WIP section,
    or a contribution about to be merged - and will finish the move itself. */
export type MoveResult = 'moved' | 'asked';

/**
 * A page that can move an issue to a column, and so lets the console do it.
 *
 * Offered by the board, and by the issue page, which is not a host: it hands
 * the console its own issue and its columns instead. Every function is the page's own - the one its
 * status bar or peek calls - so the console and the mouse go through the same
 * refusals and the same dialogs, and cannot come to disagree.
 */
export interface ConsoleMoves {
  /** The issue the page is about, or null where it is about the board. */
  pageKey: string | null;
  /** The card the board's peek is open on. */
  peekedKey: string | null;
  /** The page's own issue as a card, for a page that is not the host: the
      console has no board to find it on. The board passes none - it is the
      host, and its cards win. */
  card?: IssueCard | null;
  /** The page's columns, with `card`. The board passes none. */
  statuses?: Status[];
  projectsByKey: Map<string, Project>;
  /** Moves `key` to the column. `onOffer` is told what the move offers to close
      under it - null for nothing - in place of the page's own dialog. A refusal
      rejects with the server's error. */
  send: (key: string, statusId: number, onOffer: (offer: CloseOffer | null) => void) => Promise<MoveResult>;
  /** Sets `key`'s own priority through the page, which repaints and reloads
      itself. Absent, the console writes it and then calls `reload`. A refusal
      rejects with the server's error. */
  setPriority?: (key: string, next: PriorityOwn) => Promise<unknown>;
  /** Catches the page up after a cascade. */
  reload: () => Promise<void>;
  /** Told which keys a cascade moved. */
  onClosed?: (offer: CloseOffer, changed: string[]) => void;
}

/** What the console holds of a page's moves: its facts, and the page's
    functions through stable wrappers that call the latest of them. */
export type HeldMoves = Omit<ConsoleMoves, 'onClosed'> & {
  onClosed: NonNullable<ConsoleMoves['onClosed']>;
};

/**
 * Let the console move issues while this page is on screen. `moves` is null
 * while the page cannot. The latest functions are the ones called, so a page
 * may pass new ones every render without registering again.
 */
export function useConsoleMoves(moves: ConsoleMoves | null): void {
  const held = useContext(ConsoleContext);
  if (!held) throw new Error('useConsoleMoves outside ConsoleProvider');
  const { setMoves } = held;

  const latest = useRef<ConsoleMoves | null>(null);
  useEffect(() => {
    latest.current = moves;
  });

  const pageKey = moves?.pageKey;
  const peekedKey = moves?.peekedKey;
  const projectsByKey = moves?.projectsByKey;
  const card = moves?.card;
  const statuses = moves?.statuses;
  const offered = moves !== null;
  const setsPriority = !!moves?.setPriority;

  useEffect(() => {
    if (!offered || pageKey === undefined || peekedKey === undefined || !projectsByKey) {
      setMoves(null);
      return;
    }
    setMoves({
      pageKey,
      peekedKey,
      card,
      statuses,
      projectsByKey,
      send: (key, statusId, onOffer) => latest.current?.send(key, statusId, onOffer) ?? Promise.resolve('moved'),
      setPriority: setsPriority
        ? (key, next) => latest.current?.setPriority?.(key, next) ?? Promise.resolve()
        : undefined,
      reload: () => latest.current?.reload() ?? Promise.resolve(),
      onClosed: (offer, changed) => latest.current?.onClosed?.(offer, changed),
    });
  }, [setMoves, offered, setsPriority, pageKey, peekedKey, card, statuses, projectsByKey]);

  useEffect(() => () => setMoves(null), [setMoves]);
}
