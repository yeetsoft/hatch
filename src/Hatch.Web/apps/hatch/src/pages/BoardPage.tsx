import { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { useLocation, useNavigate, useSearchParams } from 'react-router-dom';
import {
  DndContext,
  DragOverlay,
  KeyboardSensor,
  MouseSensor,
  TouchSensor,
  useDroppable,
  useSensor,
  useSensors,
} from '@dnd-kit/core';
import type { DragEndEvent, DragOverEvent, DragStartEvent } from '@dnd-kit/core';
import { SortableContext, sortableKeyboardCoordinates, verticalListSortingStrategy } from '@dnd-kit/sortable';
import { Callout, EmptyState, type FlowRole } from '@hatch/ui';
import { deleteIssue, getAssignees, getBoard, getBoardCards, moveIssue, setPriority } from '../api/client';
import { BoardCard, CardPreview } from '../components/BoardCard';
import { TOUCH_LIFT_DELAY_MS, TOUCH_LIFT_TOLERANCE_PX, useLiftGuard } from '@hatch/ui/liftGuard';
import { BoardFilters } from '../components/BoardFilters';
import { CloseSubtreeDialog } from '../components/CloseSubtreeDialog';
import { RemandDialog } from '../components/RemandDialog';
import { SplitDialog } from '../components/SplitDialog';
import { ColumnHead } from '../components/ColumnHead';
import { FlowArrows } from '../components/FlowArrows';
import { ParkingLot, PhoneParkingLot } from '../components/ParkingLot';
import { ShowAll } from '../components/ShowAll';
import { BoardHealthStrip } from '../components/BoardHealthStrip';
import { BoardHealthToggle } from '../components/BoardHealthToggle';
import { FlowVizControl } from '../components/FlowVizControl';
import { GoToWorkControl, GoToWorkNote } from '../components/GoToWorkControl';
import { GoToWorkStatus } from '../components/GoToWorkStatus';
import { IssuePeek } from '../components/IssuePeek';
import { QueueButton, QueueControl } from '../components/QueueControl';
import { TrainsButton, TrainsControl } from '../components/TrainsControl';
import type { TrainsHandle } from '../components/TrainsControl';
import type { QueueHandle } from '../components/QueueControl';
import { ContributionMoveDialog } from '../components/ContributionMoveDialog';
import { WipOverrideDialog } from '../components/WipOverrideDialog';
import { statusVars } from '../lib/color';
import { closeOffer } from '../lib/closeSubtree';
import type { CloseOffer } from '../lib/closeSubtree';
import { cascadeEntries, dropConfirmation } from '../lib/confirmations';
import type { CascadeEntry } from '../lib/confirmations';
import { boardColumns, columnTracks, flowRoles, narrowColumns } from '../lib/columns';
import { message } from '../lib/errors';
import {
  DEFAULT_FILTER,
  assigneeFacets,
  filedByFacets,
  filterCards,
  initialProject,
  isFiltering,
  matchesFilter,
  readBoardContributions,
  readBoardFilterState,
  readBoardTypes,
  revealType,
  scrubbedFiledBy,
  scrubbedProject,
  withBoardFilter,
  writeBoardProject,
  writeBoardContributions,
  writeBoardTypes,
} from '../lib/filter';
import type { CardFilter } from '../lib/filter';
import { awaitingHuman, humanWorkBeneath } from '../lib/awaitsHuman';
import { OPEN_QUEUE, OPEN_TRAINS, OPEN_TRAINS_AT, cardsInScope, withoutOpenQueue, withoutOpenTrains } from '../lib/scope';
import { aimAt } from '../lib/aim';
import { boardLoader } from '../lib/flowViz';
import { countsOf, fullCount } from '../lib/terminalCounts';
import type { FlowBoard } from '../lib/flowViz';
import { whereOnBoard } from '../lib/goTo';
import { planGoToWork, statusLine } from '../lib/goToWork';
import { carried, readCollapsedEpics, toggleCollapsed, writeCollapsedEpics } from '../lib/storiesOnEpics';
import { pinnedBoard, readBoardView, resolveBoardLayout, startsCollapsed, writeBoardView } from '../lib/phoneBoard';
import type { BoardView } from '../lib/phoneBoard';
import { CLOUD, columnDroppableId, place, sendTo, targetStatusId } from '../lib/place';
import type { Placement } from '../lib/place';
import { columnBlocked, confirmMove } from '../lib/protectedColumns';
import { cardAge } from '../lib/cardAge';
import { flowBand, flowSentence } from '../lib/queue';
import { chains } from '../lib/chains';
import { spotlight } from '../lib/spotlight';
import type { Spot } from '../lib/spotlight';
import type { QueueEntry } from '../types';
import { askingCount } from '../lib/questions';
import { isWaiting } from '../lib/schedule';
import { lineage } from '../lib/lineage';
import type { LineageCard } from '../lib/lineage';
import { isEscapeShortcut, isTypingTarget, isUndoShortcut } from '../lib/shortcuts';
import { useConsoleHost, useConsoleMoves } from '../lib/useConsole';
import type { MoveResult } from '../lib/useConsole';
import { useCloseSubtree } from '../lib/useCloseSubtree';
import { useRemand } from '../lib/useRemand';
import { useSplit } from '../lib/useSplit';
import { deferredNames, splitAskedConfirmation, splitConfirmation } from '../lib/split';
import { dreamHref, remandOffer, remandedSentence, showCloud } from '../lib/remand';
import type { RemandOffer } from '../lib/remand';
import { useIssueConfirmations } from '../lib/useIssueConfirmations';
import { useFrameDrawn } from '../lib/useFrameGateContext';
import { useLoaded } from '../lib/useLoaded';
import { useRunners } from '../lib/useRunners';
import { readStripShown, stripMark, writeStripShown } from '../lib/boardStrip';
import { POLL_MS } from '../lib/refresh';
import { useScope } from '../lib/useScope';
import { hasMultipleProjects, useProjects } from '../lib/useProjects';
import { usePhone, useStandalone } from '../lib/viewport';
import { useMoveConfirmation } from '../lib/useMoveConfirmation';
import { useWipOverride } from '../lib/useWipOverride';
import { useBoardCards } from '../lib/useBoardCards';
import { isSettled } from '../lib/columns';
import { applyLevel, applyMove, everyCard, lotCards, parkedRead, parkingLot, readLotOpen, withLotOpen } from '../lib/parkingLot';
import { overridden, wipRefusal } from '../lib/wipOverride';
import { meterText, preview, runs, tightest } from '../lib/wip';
import type { Tightness } from '../lib/wip';
import { WipBands } from '../components/WipBands';
import type { PriorityOwn } from '../lib/priority';
import type { AssigneeDirectory, Board, ColumnNormal, Issue, IssueCard, Project, Status, Wip } from '../types';
import { ScopeGate } from '../components/ScopeGate';

/** The URL's whole vocabulary here: which project, by key - the same param
    PlanPage's picker uses. */
const PROJECT = 'project';

/** How long the ring stays on a card the console found once its peek has
 *  closed: long enough to see where the eye was sent, short enough not to look
 *  like the card is selected. */
export const FOUND_LINGER_MS = 2000;

export function BoardPage() {
  return (
    <ScopeGate>
      <BoardContent />
    </ScopeGate>
  );
}

function BoardContent() {
  const isPhone = usePhone();
  const pinned = pinnedBoard(isPhone, useStandalone());

  // The chosen layout at phone width, seeded from storage and written on
  // every press of the toggle - off the phone this is always 'full' (AC7),
  // whatever is stored. See lib/phoneBoard.ts.
  const [view, setView] = useState<BoardView>(readBoardView);
  const layout = resolveBoardLayout(isPhone, view);
  const stacked = layout === 'stacked';

  // Off on every open, and not remembered - a press is for this look at the
  // board, not a standing preference. Never on at phone width: the stacked
  // layout's own PhoneColumn never gets a rows map, so a band would have
  // nowhere to land.
  const [flowViz, setFlowViz] = useState(false);
  /* The page asks for each Done column's newest cards and each Draft,
     Breakdown and Backlog column's first. A "Show all" press adds that one
     column here, and nothing resets it: it holds through reloads and polls
     until the page is left. The loader changes, so the read goes at once, and
     useLoaded keeps the old cards on screen until the answer lands. */
  const [fullColumns, setFullColumns] = useState<ReadonlySet<number>>(() => new Set());
  /* Whether the health strip is drawn. Above the early returns with the other
     state; the strip reads only while it is mounted, so hidden means no read. */
  const [stripShown, setStripShown] = useState(readStripShown);
  /* Whether the shown strip's first read has been answered. Until it has, the
     strip is still to come, and it lands above the columns and moves every
     card down: the page's root says so (stripMark), for a program that is
     about to read where something is. The setter is stable, so the strip is
     handed the same function on every render. */
  const [stripSettled, setStripSettled] = useState(false);
  const onStripSettled = useCallback(() => setStripSettled(true), []);
  const flowing = flowViz && !stacked;

  // The card under the cursor and the column it is over, kept only for the
  // duration of a drag: one paints the overlay, the other lights up the column
  // the drop would land in. Above the loader, which pauses its refresh for both.
  const [dragging, setDragging] = useState<IssueCard | null>(null);
  const [over, setOver] = useState<number | null>(null);
  // Whether the drag is over the dream cloud - which is no column, so `over` is null for it.
  const [overCloud, setOverCloud] = useState(false);
  /* How many moves are on their way to the server. A drop paints the card in its
     new column before the request, and a refresh landing in that window would
     draw it back. A count and not a flag, so a second drop made while the first
     is still out cannot lift the guard early. */
  const [moving, setMoving] = useState(0);

  // The key Callout.Group reports as open, null when none - a pointer over a
  // band or a card holding keyboard focus, whichever last changed it.
  const [hoveredKey, setHoveredKey] = useState<string | null>(null);

  // Above the loader, which reads `filter.needsPerson`: a hook cannot be called
  // before the state it takes its argument from.
  const [params, setParams] = useSearchParams();
  const location = useLocation();
  const navigate = useNavigate();
  const queue = useRef<QueueHandle>(null);
  const trains = useRef<TrainsHandle>(null);
  /* Three parts of the filter outlive the page: the types, the contributions and the
     project are read from the browser's storage (readBoardTypes,
     initialProject) on the way into local state, rather than off `params`
     or storage on every render - a pasted link's `?project=` wins over
     storage when it names one. The write-back lives in its own
     effect, below. The rest - the box, Needs a person, the assignee and Filed
     by - is the page's own and is lost when it unmounts, except that Open in
     Search leaves it on the history entry (`onBeforeOpen`), so Back reads it
     here (readBoardFilterState). */
  const [filter, setFilter] = useState<CardFilter>(() => ({
    ...DEFAULT_FILTER,
    ...readBoardFilterState(location.state),
    types: readBoardTypes(),
    contributions: readBoardContributions(),
    project: initialProject(params.get(PROJECT)),
  }));

  /* Whether the Parking Lot is open. Kept on the history entry, as the filter
     is, so it holds through Back and a fresh open starts closed. Written back
     whenever the entry says otherwise, so a navigation that drops the state
     does not close the lot under the person. */
  const [lotOpen, setLotOpen] = useState(() => readLotOpen(location.state));
  useEffect(() => {
    if (readLotOpen(location.state) === lotOpen) return;
    navigate(location, { replace: true, state: withLotOpen(location.state, lotOpen) });
  }, [lotOpen, location, navigate]);

  // The queue is read for the flow view and for the Needs a person switch, which
  // works at phone width too, so unlike `flowing` this has no `!stacked`.
  const queueing = flowing || filter.needsPerson;
  // A changed `load` re-runs useLoaded's effect, so pressing FlowVizControl
  // or Needs a person reads at once rather than waiting for the next 30s tick - see
  // lib/flowViz.ts. Board and queue land under one ledger this way, so the
  // drag/move pause below holds both.
  const {
    data: board,
    setData: setBoard,
    error,
    setError,
    reload,
  } = useLoaded<FlowBoard>(boardLoader(queueing, fullColumns, parkedRead(lotOpen, filter)), {
    everyMs: POLL_MS,
    paused: dragging !== null || moving > 0,
  });
  // The frame's own reads (the attention bar, the battery) start once the board has drawn.
  useFrameDrawn(board !== null);
  const { projects, byKey: projectsByKey, loaded } = useProjects();
  const showProjectMark = hasMultipleProjects(projects);
  const scope = useScope();
  /* Derived from this page's own `projects`, not `scope.projects`:
     `useProjects` fetches per call, so the provider's list can land after
     this page's, and an empty `scope.projects` would scrub every project
     key below before this page's own list has even landed. */
  const offered = useMemo(
    () => (scope.isScoped ? projects.filter((p) => scope.keys.includes(p.key)) : projects),
    [projects, scope.isScoped, scope.keys],
  );
  /* The one runners read on this page: the queue modal lists the rows and the
     Go to Work button plans from them. The 20s poll re-renders, which is enough
     to age a silent runner to gone, since the plan takes its own clock. */
  const { runners, reload: reloadRunners } = useRunners(true);
  const goToWork = useMemo(() => planGoToWork(runners, new Date()), [runners]);
  const status = useMemo(() => statusLine(runners, new Date()), [runners]);
  /* Who is signed in, read once for the whole board rather than once per card
     opened. The summary needs it to know whether to offer the expedite press -
     the write is a person's - and a dialog that fetched its own copy would ask
     again every time somebody clicked a card. Null where it could not be read,
     which leaves the press unoffered and the state still drawn. */
  const [directory, setDirectory] = useState<AssigneeDirectory | null>(null);

  /* Wraps the plain setter so a change to the project also writes (or drops)
     `?project=` - replaced rather than pushed, exactly as PlanPage's picker
     does, since flipping a filter is not a place worth six presses of Back -
     and a change to the types is remembered. The types are compared by
     reference: the Types control hands back a fresh array on every change,
     and so does revealType, while every other change spreads the filter and
     keeps it. */
  const changeFilter = useCallback(
    (next: CardFilter) => {
      setFilter((prev) => {
        if (next.types !== prev.types) writeBoardTypes(next.types);
        if (next.contributions !== prev.contributions) writeBoardContributions(next.contributions);
        if (next.project !== prev.project) {
          const nextParams = new URLSearchParams(params);
          if (next.project) nextParams.set(PROJECT, next.project);
          else nextParams.delete(PROJECT);
          setParams(nextParams, { replace: true, state: location.state });
        }
        return next;
      });
    },
    [params, setParams, location.state],
  );

  // Persists the project on every change, whatever moved it - a URL-seeded
  // value on mount, a picker press through changeFilter, or the stale-key
  // scrub below clearing it back to ''.
  useEffect(() => {
    writeBoardProject(filter.project);
  }, [filter.project]);

  /** The card a click opened a summary for. Null when the dialog is closed. */
  const [peeking, setPeeking] = useState<IssueCard | null>(null);

  /* The console, and the card it found. `found` is a key, drawn as a ring; it
     outlives the peek by FOUND_LINGER_MS. `pending` is the card a take has
     chosen and not yet peeked, for the one render in which the board has
     opened its fold and can be asked where the card is. */
  const [found, setFound] = useState<string | null>(null);
  const [pending, setPending] = useState<IssueCard | null>(null);
  const linger = useRef<number | undefined>(undefined);
  const stopLinger = useCallback(() => window.clearTimeout(linger.current), []);
  useEffect(() => stopLinger, [stopLinger]);

  // A click on a card is somewhere else to look: the ring is done.
  const peek = useCallback(
    (card: IssueCard) => {
      stopLinger();
      setFound(null);
      setPeeking(card);
    },
    [stopLinger],
  );

  const closePeek = useCallback(() => {
    setPeeking(null);
    stopLinger();
    linger.current = window.setTimeout(() => setFound(null), FOUND_LINGER_MS);
  }, [stopLinger]);

  // The corner's chicklets: a drop raises one, and its Undo moves the card
  // back from wherever the operator is by then.
  const { moved, parked, remanded, split: raiseSplit, cascaded, undoNewest, onUndone } = useIssueConfirmations();

  /* Where each descendant of a card offered a close stood before the drop,
     held by the card's key until the operator answers. By then the board has
     been repainted and reloaded, and the answer to "back to where?" is gone
     from it. */
  const beforeClose = useRef(new Map<string, CascadeEntry[]>());
  const closed = useCallback(
    (offer: CloseOffer, changed: string[]) => {
      const entries = (beforeClose.current.get(offer.key) ?? []).filter((e) => changed.includes(e.key));
      cascaded(offer.key, entries);
    },
    [cascaded],
  );

  // The offer to close everything under a card dropped into a terminal column.
  const closing = useCloseSubtree(reload, closed);
  const { ask } = closing;

  // The offer to remand a card dropped on the dream cloud, and everything under
  // it, to a dream. The drop moved nothing; the chicklet is raised once the
  // server has said yes and the board has caught up.
  const remanding = useRemand(
    reload,
    useCallback(
      (offer: RemandOffer, result) =>
        remanded({
          issueKey: offer.key,
          title: offer.title,
          note: remandedSentence(offer.key, result),
          dreamHref: dreamHref(offer.key),
        }),
      [remanded],
    ),
  );
  const { ask: askRemand } = remanding;

  // The dialog Split raises from a card's peek. Nothing is written until its
  // press; the board reads again and the corner says what was made.
  const [splits, setSplits] = useState(0);
  const splitting = useSplit(
    reload,
    useCallback(
      (result) => {
        raiseSplit(splitConfirmation(result));
        // The peek under the dialog, if any, reads its card again: a split
        // made from its own Split button leaves a note the first read missed.
        setSplits((n) => n + 1);
      },
      [raiseSplit],
    ),
    useCallback((issue) => raiseSplit(splitAskedConfirmation(issue)), [raiseSplit]),
  );
  const { ask: askSplit } = splitting;

  // The dialog a drop into a full WIP section raises. `reload` is its
  // `onLeave`: Leave it, or dismissing it, catches the board up with the card
  // commit's own catch has already put back.
  const wip = useWipOverride(reload);

  // The second look at a contribution moving into a column that merges pull
  // requests. Asked before `commit`, so Leave it has nothing to put back.
  const contributionMove = useMoveConfirmation();
  const { ask: askContribution } = contributionMove;

  useEffect(() => {
    getAssignees().then(setDirectory).catch(() => {
      // And without the directory: every card still draws, and the summary
      // says whether an issue is expedited without offering to change it.
    });
  }, []);

  useEffect(() => {
    // Projects have not loaded yet - an empty list here is "not fetched",
    // not "no projects exist", and must not be read as the latter.
    if (!loaded) return;
    // A key in the URL or remembered that names no offered project reads as
    // all in scope, and the param is dropped - the picker has nothing to
    // show it as chosen.
    setFilter((prev) => {
      const scrubbed = scrubbedProject(prev.project, offered);
      if (scrubbed === prev.project) return prev;
      const nextParams = new URLSearchParams(params);
      nextParams.delete(PROJECT);
      setParams(nextParams, { replace: true, state: location.state });
      return { ...prev, project: scrubbed };
    });
  }, [offered, loaded]);

  // A few pixels before a mouse drag begins, so the same element can be a link
  // and a card - tapping one opens the issue, dragging one moves it. A touch
  // instead waits out a press-and-hold, so a swipe scrolls rather than lifts.
  const sensors = useSensors(
    useSensor(MouseSensor, { activationConstraint: { distance: 5 } }),
    useSensor(TouchSensor, {
      activationConstraint: { delay: TOUCH_LIFT_DELAY_MS, tolerance: TOUCH_LIFT_TOLERANCE_PX },
    }),
    useSensor(KeyboardSensor, { coordinateGetter: sortableKeyboardCoordinates }),
  );

  /* The columns' own cards. What a column draws, counts, drops on or hides is
     worked out on these alone. */
  const cards = cardsInScope(board?.issues ?? [], scope.keys);
  /* The card a level change has repainted and not yet had an answer for. */
  const [levelling, setLevelling] = useState<string | null>(null);

  /* A peeked card the board no longer holds - paused from its own peek with the
     lot closed - is read by key, and again with every board, so the peek's
     status picker goes on moving it. */
  const lostPeek =
    peeking &&
    board &&
    !board.issues.some((i) => i.key === peeking.key) &&
    !board.parkedCards?.some((i) => i.key === peeking.key)
      ? peeking.key
      : null;
  // Not while its level change is on its way: the answer would be the card before it.
  const lostRead = useBoardCards(lostPeek && lostPeek !== levelling ? [lostPeek] : [], board);
  const extra = lostPeek ? (lostRead.byKey.get(lostPeek) ?? peeking) : null;
  /* Every card the page holds, the lot's among them: what anything that looks a
     card up, or walks ancestry, reads. Memoised, since the console keys on it. */
  const all = useMemo(
    () => everyCard(board?.issues ?? [], board?.parkedCards, extra),
    [board?.issues, board?.parkedCards, extra],
  );
  const scoped = useMemo(() => cardsInScope(all, scope.keys), [all, scope.keys]);
  /* The same cards by key, for the peek's strip to draw what a card waits on. A card the
     reader's scope does not hold is not in it, so the strip never names one. */
  const scopedByKey = useMemo(() => new Map(scoped.map((card) => [card.key, card])), [scoped]);
  /* Which cards have open human work somewhere beneath them. Worked out on `scoped`
     - never filtered - so a filter hiding the human card does not take
     the border off the epic it is holding up. */
  const awaiting = useMemo(() => awaitingHuman(scoped, board?.statuses ?? []), [scoped, board?.statuses]);
  /* Decided on the whole board, never on `vis`: a story is carried because of
     where its epic stands, not because a filter happens to show it, so the
     type filter hiding an epic hides the stories it carries too. */
  const {
    carried: carriedKeys,
    storiesByEpic,
    trimmedByEpic,
  } = useMemo(
    () =>
      carried(
        scoped,
        cardsInScope(board?.pastHorizon ?? [], scope.keys),
        board?.statuses ?? [],
        projectsByKey,
        board?.trimmedStories ?? {},
      ),
    [board, scoped, projectsByKey, scope.keys],
  );
  /* How many of a limited column's cards (Done, Draft, Breakdown, Backlog) a
     limited read left out, and how many it holds in all. Worked out against the cards *loaded* into the column
     (`cards`: scoped, before the carry and the filter), never the ones drawn:
     the carry and the filter both take drawn cards away, and a press offered
     over a column with nothing left out would load nothing. */
  const leftOut = (status: Status): { unloaded: number; total: number } => {
    const total = fullCount(countsOf(board), status.id, scope.keys);
    if (total === null) return { unloaded: 0, total: 0 };
    const loaded = cards.filter((i) => i.statusId === status.id).length;
    return { unloaded: Math.max(0, total - loaded), total };
  };
  /* Which epics have folded their stories away, kept per browser. */
  const [collapsedEpics, setCollapsedEpics] = useState(readCollapsedEpics);
  const toggleEpic = useCallback((key: string) => {
    setCollapsedEpics((prev) => {
      const next = toggleCollapsed(prev, key);
      writeCollapsedEpics(next);
      return next;
    });
  }, []);
  /* Who filed the cards on the whole board, not on what survives the filter, so
     choosing somebody does not empty the list you chose them from. */
  const filers = useMemo(() => filedByFacets(scoped), [scoped]);
  /* The stored `filedBy` can name someone who has left the board when the cards
     refresh, so it is scrubbed on the way out rather than in an effect: what is
     drawn is `shown`, and `changeFilter` still takes and stores the raw filter. */
  const shown = useMemo(() => {
    const filedBy = scrubbedFiledBy(
      filter.filedBy,
      filers.map((f) => f.name),
    );
    return filedBy === filter.filedBy ? filter : { ...filter, filedBy };
  }, [filter, filers]);
  /* The work queue keyed by `row.issue.key`, for a lookup rather than a scan:
     null before the queue has landed or when its read failed, and while
     neither the flow view nor Needs a person is asking for it. Cards the
     Needs a person switch reads, and (through `rows`) the bands the flow view draws. */
  const queueRows = useMemo(
    () => (board?.queue ? new Map(board.queue.map((row) => [row.issue.key, row])) : null),
    [board?.queue],
  );
  /* Grouped once per status, right where the filter's own output would
     otherwise have been a flat list: `Column`/`PhoneColumn` just filter this
     by statusId (unchanged), so a column's drawn order falls out of this one
     place rather than every reader of `visible` needing its own opinion
     about lineage. Ancestry is `scoped`, never `vis` - it is walked over
     every card held, exactly as lib/lineage.ts's docstring requires, so a
     parent hidden by the type filter still costs its children no depth. */
  const visible: LineageCard[] = useMemo(() => {
    const vis = filterCards(cards, shown, storiesByEpic, filter.needsPerson ? queueRows : null);
    const carriedCards = vis.filter((c) => !carriedKeys.has(c.key));
    const statusIds: number[] = [];
    for (const c of carriedCards) if (!statusIds.includes(c.statusId)) statusIds.push(c.statusId);
    return statusIds.flatMap((id) => lineage(scoped, carriedCards.filter((c) => c.statusId === id)));
  }, [cards, scoped, shown, carriedKeys, storiesByEpic, filter.needsPerson, queueRows]);

  /* The board's own columns. The API sends every status - the issue page needs
     the deferred ones to offer them - and this is where they stop, so a parked
     column is never drawn and never a drop target. The cards sitting in one are
     dropped with it: there is no lane for them here, which is the point of
     shelving something, and they are still a click away by key or from their
     parent's Filed under list. */
  const columns = useMemo(() => boardColumns(board?.statuses ?? []), [board?.statuses]);
  const flow = useMemo(() => flowRoles(board?.statuses ?? []), [board?.statuses]);
  /* What the Parking Lot holds, and the ones of it the filter lets through. */
  const inLot = useMemo(
    () => lotCards(cardsInScope(board?.parkedCards ?? [], scope.keys), columns, carriedKeys, scoped, projectsByKey),
    [board?.parkedCards, scope.keys, columns, carriedKeys, scoped, projectsByKey],
  );
  const lotMatched = useMemo(
    () => filterCards(inLot, shown, storiesByEpic, filter.needsPerson ? queueRows : null),
    [inLot, shown, storiesByEpic, filter.needsPerson, queueRows],
  );
  const lot = board
    ? parkingLot({
        columns,
        parkedCounts: board.parkedCounts,
        columnCounts: countsOf(board),
        loaded: board.parkedCards !== undefined,
        cards: inLot,
        matched: lotMatched,
        all: scoped,
        columnCards: cards,
        scopeKeys: scope.keys,
        filter: shown,
      })
    : null;
  const visibleKeys = useMemo(() => new Set([...visible, ...lotMatched].map((c) => c.key)), [visible, lotMatched]);
  /* A column that shows no card is drawn at half width. Measured over
     `visible` - after the filter, before Column's own waiting fold - so a
     column holding only folded cards keeps its width. Recomputed every render
     the cards or the filter change, which is what makes it live. */
  const narrow = useMemo(() => narrowColumns(columns, visible), [columns, visible]);

  /* For Column's BoardCard calls to band a card - null while flow-viz is off,
     or before its queue has landed. */
  const rows = flowing ? queueRows : null;

  // Null while flow-viz is off or a drag is underway, else the key
  // Callout.Group reports open - the group already reports null while
  // suspended during a drag, this is belt and braces.
  const hovered = flowing && dragging === null ? hoveredKey : null;
  const spots = useMemo(() => spotlight(hovered, all, board?.queue ?? []), [hovered, all, board?.queue]);
  // A parked card has no band and no arrow runs to or from it.
  const edges = useMemo(() => {
    const parked = new Set(all.filter((c) => c.parked).map((c) => c.key));
    return chains(hovered, all, board?.queue ?? []).filter((e) => !parked.has(e.from) && !parked.has(e.to));
  }, [hovered, all, board?.queue]);

  /* How full the WIP section is, and which of the drawn columns are in it -
     read from board.wip and nothing else, so a column flagged isWip with no
     limit set draws no band at all. Named `section`, not `wip`: HA-92 binds
     that name to its own hook inside this component. */
  const section: Wip | null = board?.wip ?? null;
  const zone = useMemo(() => runs(columns, section), [columns, section]);
  const zoneIds = useMemo(() => new Set(zone.flatMap((run) => run.statusIds)), [zone]);

  /* The card a drop just sent into the section, held from onDragEnd until the
     reload that follows it lands - see the comment there. Set and cleared by
     onDragEnd alone, never by commit, since commit is shared with the peek's
     status picker and a press there has nothing to do with a drag's preview. */
  const [landing, setLanding] = useState<IssueCard | null>(null);

  // The counts and the tint the band and the lit columns draw: each slice's
  // own load, or one more for as long as a card of its type sits outside it.
  const loads = section ? preview(section, dragging ?? landing) : [];
  const tint: Tightness | null = section ? tightest(section, loads) : null;
  // The stacked layout's own header note (AC5): the one sentence WipBands
  // already draws across the run, read here for PhoneColumn instead of a
  // band it never draws.
  const wipText = section ? meterText(section, loads) : null;
  const previewing =
    section !== null &&
    dragging !== null &&
    section.slices.some((slice, i) => slice.limit !== null && loads[i] > slice.load);

  // Reads the pointer against the board's own ids rather than dnd-kit's
  // default corner-distance scoring - see lib/aim.ts for why that matters.
  const collisionDetection = useMemo(() => aimAt(board?.issues ?? []), [board?.issues]);

  /* Derived from the whole board rather than from what survives the filter,
     so choosing somebody does not empty the list you chose them from. */
  const assignees = useMemo(() => assigneeFacets(scoped), [scoped]);

  /**
   * One move path for a drop and a press: apply it optimistically, send it,
   * and raise what it earns - the close offer, and the chicklet with its
   * Undo. Shared so the peek's status picker gets everything a drag gets.
   *
   * `fromStatusId` is the peek's alone: sent, a stale board gets the server's
   * 409 sentence instead of silently overwriting a move the loop made while
   * the peek sat open. A drag does not send one - see docs/hatch.md,
   * *Rejected*, for why that stays a drag's own gesture.
   *
   * Throws on a refusal rather than catching it, so the two callers can
   * answer differently: `onDragEnd` shows it on the board, `send` reloads and
   * lets the peek show it instead. A WIP refusal is the one exception - it is
   * swallowed here, behind the dialog, so a drag and a peek press get it
   * uniformly rather than one getting a dialog and the other a bare inline
   * sentence.
   *
   * `onOffer` is where the question about what is under the card goes in place
   * of the board's own dialog: the console asks it inline. Returns `asked` when
   * a WIP dialog took the move over, and `moved` otherwise.
   *
   * The retry reaches `commit` through `commitRef` rather than by name, so the
   * override call sits inside `commit`'s own body without reading the `const`
   * while it is still being assigned.
   */
  const commitRef = useRef<
    (
      placed: Placement,
      fromStatusId?: number,
      override?: boolean,
      onOffer?: (offer: CloseOffer | null) => void,
    ) => Promise<MoveResult>
  >(() => Promise.resolve('moved'));
  const commit = useCallback(
    async (
      placed: Placement,
      fromStatusId?: number,
      override = false,
      onOffer?: (offer: CloseOffer | null) => void,
    ): Promise<MoveResult> => {
      if (!board) return 'moved';

      // Read off every card rather than off `visible`, and before the repaint:
      // a card the filter is hiding is still work under this issue, one folded
      // off by a ready date is too, and this is the subtree as it stood when
      // the card was let go. Asked further down, once the move has come back.
      const whole = { ...board, issues: all };
      const was = all.find((i) => i.key === placed.key)?.statusId ?? null;
      const offer = closeOffer(whole, placed.key, was, placed.statusId);
      // Parked tickets the page was not sent may sit under this one.
      const target = board.statuses.find((s) => s.id === placed.statusId);
      const unseen = holdsParked(board) && was !== placed.statusId && isSettled(target);

      // Only a change of column is a transition worth confirming - the server
      // writes no event for a reorder either. What would put the card back is
      // read now, off the board as it stood: after the repaint below, the card
      // and its old neighbours are somewhere else.
      const move = dropConfirmation(whole, placed.key, placed.statusId);
      if (offer) beforeClose.current.set(offer.key, cascadeEntries(whole, offer));

      // Applied before the request so the card does not spring back under the
      // cursor for a round trip. A refusal reloads, which is the honest
      // correction: whatever the server thinks is what the board shows.
      setMoving((n) => n + 1);
      setBoard({ ...board, ...applyMove(board, placed.issues, placed.key) });

      const base = { statusId: placed.statusId, afterKey: placed.afterKey, beforeKey: placed.beforeKey, fromStatusId };
      const request = override ? overridden(base) : base;

      try {
        await moveIssue(placed.key, request);
        // Confirmed as soon as the server accepts it: the repaint above already
        // shows the move, so the chicklet needs no board read behind it. The
        // reload is not waited on; its answer replaces the board when it lands.
        if (move) moved(move);
        void reload();
        let asking = offer;
        if (unseen) {
          try {
            const fresh = await getBoard();
            asking = closeOffer(fresh, placed.key, was, placed.statusId);
            if (asking) beforeClose.current.set(asking.key, cascadeEntries(fresh, asking));
          } catch {
            // The offer from the cards the page holds stands.
          }
        }
        (onOffer ?? ask)(asking);
        return 'moved';
      } catch (err) {
        // The card goes back at once, from the board as it stood before the
        // drag; the reload that follows is the honest correction.
        setBoard(board);
        const refusal = wipRefusal(err);
        if (refusal && !override) {
          void reload();
          wip.ask(placed.key, refusal, async () => {
            await commitRef.current(placed, fromStatusId, true);
          });
          return 'asked';
        }
        throw err;
      } finally {
        setMoving((n) => n - 1);
      }
    },
    [board, all, setBoard, reload, ask, moved, wip],
  );
  // Synced in an effect rather than during render, so a ref read is never a
  // render-time access - the retry only ever runs later, from a press.
  useEffect(() => {
    commitRef.current = commit;
  }, [commit]);

  /* The columns with cards not loaded, which a drop on the foot of must send to
     the true bottom (lib/place.ts). Same arithmetic as the header's press. */
  const limitedIds = columns
    .filter((s) => leftOut(s).unloaded > 0)
    .map((s) => s.id)
    .join(',');
  const limited = useMemo(() => new Set(limitedIds === '' ? [] : limitedIds.split(',').map(Number)), [limitedIds]);

  /* The remand dialog lists what is under the card, the parked tickets the page
     was not sent included, so those are read first. */
  const offerRemand = useCallback(
    (key: string, statusId?: number) => {
      if (!board) return;
      const held = () => askRemand(remandOffer({ ...board, issues: all }, key, statusId));
      if (!holdsParked(board)) held();
      else void getBoard().then((fresh) => askRemand(remandOffer(fresh, key, statusId)), held);
    },
    [board, all, askRemand],
  );

  const onDragEnd = useCallback(
    async (event: DragEndEvent) => {
      setDragging(null);
      setOver(null);
      setOverCloud(false);
      if (!board) return;

      // The cloud moves nothing: it asks, and the card stays where it is until
      // the dialog is answered.
      if (event.over?.id === CLOUD) {
        offerRemand(String(event.active.id));
        return;
      }

      const placed = place(board.issues, visible, String(event.active.id), event.over ? String(event.over.id) : null, limited);
      if (!placed) return;

      const drop = async () => {
        // Held past the repaint below and past the request, so the preview
        // does not go back to rest and then jump again once the reload's own
        // wip catches up - see lib/wip.ts's preview and the decision on the
        // ticket this implements.
        if (zoneIds.has(placed.statusId)) {
          setLanding(board.issues.find((i) => i.key === placed.key) ?? null);
        }

        try {
          await commit(placed);
        } catch (err) {
          // Nothing is asked here: a move the server refused closed nothing.
          setError(message(err));
          void reload();
        } finally {
          setLanding(null);
        }
      };

      // Nothing has been repainted yet, so Leave it needs no reload.
      const sentence = contributionSentence(board, placed);
      if (sentence) askContribution(placed.key, sentence, drop);
      else await drop();
    },
    [board, visible, limited, commit, setError, reload, zoneIds, askContribution, offerRemand],
  );

  /** The peek's status picker, sending a card to a column by a press rather
      than a drag. `fromStatusId` is the column the board currently holds the
      card in, so a peek left open on a board the loop has since moved the
      card on gets the server's refusal rather than overwriting it.

      The console sends through it too, with `onOffer` to ask about what is
      under the card its own way. `asked` is returned where a contribution's
      confirmation or a WIP dialog took the move over; either then finishes it
      with the board's own dialog, so `onOffer` is not carried into them. */
  const send = useCallback(
    async (key: string, statusId: number, onOffer?: (offer: CloseOffer | null) => void): Promise<MoveResult> => {
      if (!board) return 'moved';
      const placed = sendTo(all, key, statusId);
      if (!placed) return 'moved';

      const sentence = contributionSentence({ ...board, issues: all }, placed);
      const was = all.find((i) => i.key === key)?.statusId;
      const go = async (offer: ((offer: CloseOffer | null) => void) | undefined) => {
        try {
          return await commit(placed, was, false, offer);
        } catch (err) {
          // Reloaded rather than shown here: this line is hidden behind the
          // peek, and the rethrow is what lets the dialog show it instead.
          await reload();
          throw err;
        }
      };

      if (sentence) {
        askContribution(key, sentence, async () => {
          await go(undefined);
        });
        return 'asked';
      }
      return go(onOffer);
    },
    [board, all, commit, reload, askContribution],
  );

  /** A new level of its own for a card, from the peek or the console. Where it
      parks the card, or brings it back, the board is painted before the request,
      as a move is, and a parking raises the chicklet with its Undo. */
  const setLevel = useCallback(
    async (key: string, next: PriorityOwn): Promise<Issue> => {
      const card = all.find((i) => i.key === key);
      // A story drawn as a dot stays where its epic is, whatever its own level.
      const painted =
        board && card && !carriedKeys.has(key)
          ? applyLevel(board, card, next, all, new Date().toISOString(), storiesByEpic.get(key))
          : null;
      const repeek = (to: IssueCard) => setPeeking((open) => (open?.key === key ? to : open));

      setMoving((n) => n + 1);
      if (board && painted) {
        const { card: levelled, ...lists } = painted;
        setBoard({ ...board, ...lists });
        repeek(levelled);
        setLevelling(key);
      }

      try {
        const issue = await setPriority(key, next);
        // The server's answer says nothing is parked in a done column or a
        // deferred one, and a ticket parked already is not news.
        if (card && !card.parked && issue.parked) {
          parked({ issueKey: key, title: card.title, restore: card.priorityOwn });
        }
        void reload();
        return issue;
      } catch (err) {
        if (board && painted && card) {
          setBoard(board);
          repeek(card);
        }
        void reload();
        throw err;
      } finally {
        setMoving((n) => n - 1);
        setLevelling((was) => (was === key ? null : was));
      }
    },
    [board, all, carriedKeys, storiesByEpic, setBoard, reload, parked],
  );

  /** The peek's Delete, once it has been confirmed there. A refusal propagates
      to the dialog untouched, and nothing is reloaded because nothing changed. */
  const remove = useCallback(
    async (key: string) => {
      await deleteIssue(key);
      closePeek();
      await reload();
    },
    [closePeek, reload],
  );

  // Undo on the board's own account: this listener is mounted only while the
  // board is the page on screen, so a keystroke made anywhere else cannot
  // rearrange it. Each condition below leaves the key to whoever else wants it -
  // a text field's own undo above all.
  const dragUnderway = dragging !== null;
  useLiftGuard(dragUnderway);
  useEffect(() => {
    if (dragUnderway) return;

    const onKeyDown = (e: KeyboardEvent) => {
      if (!isUndoShortcut(e) || e.defaultPrevented) return;
      if (isTypingTarget(document.activeElement as HTMLElement | null)) return;
      // Every Modal marks itself so: a dialog is open, and it has the operator's attention.
      if (document.querySelector('[aria-modal="true"]')) return;

      if (undoNewest()) e.preventDefault();
    };

    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [dragUnderway, undoNewest]);

  // Escape turns the banding off, once nothing smaller has taken it: a dialog's own Escape
  // closes it first (it prevents the key's default, and a dialog still drawn blocks this),
  // a filter menu stops its Escape before the document, and a text box keeps it.
  useEffect(() => {
    if (!flowViz) return;

    const onKeyDown = (e: KeyboardEvent) => {
      if (!isEscapeShortcut(e) || e.defaultPrevented) return;
      if (isTypingTarget(document.activeElement as HTMLElement | null)) return;
      if (document.querySelector('[aria-modal="true"]')) return;

      setFlowViz(false);
    };

    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [flowViz]);

  /* The console is the app's, not the board's: `/` opens it from every page (see
     components/ConsoleProvider.tsx). The board offers its issues, so it lists
     them without a read of its own, and keeps what a take does - mark the card
     and peek it - or, where the card is not on the board to be marked, peek it
     and leave the filter, the folds and the scroll alone. Above the early
     returns, for hook order; `onTake` is called by the console as the latest
     one, so it may close over this render. */
  const boundForLot = (card: IssueCard): boolean => !!card.parked && !board?.issues.some((i) => i.key === card.key);
  const onTake = (card: IssueCard) => {
    stopLinger();
    // A parked card the columns do not hold is in the lot: it opens, unless the
    // filter or the scope would hide the card there too.
    if (
      boundForLot(card) &&
      cardsInScope([card], scope.keys).length > 0 &&
      matchesFilter(card, shown, storiesByEpic, filter.needsPerson ? queueRows : null)
    ) {
      setLotOpen(true);
      setFound(card.key);
      setPending(card);
    } else if (!boundForLot(card) && whereOnBoard(card, visibleKeys, columns) === 'drawn') {
      setFound(card.key);
      setPending(card);
    } else {
      setFound(null);
      setPeeking(card);
    }
  };
  const latestTake = useRef(onTake);
  useEffect(() => {
    latestTake.current = onTake;
  });
  /* A key the console holds no card for may be a parked ticket the lot has not
     been sent: read it, and bring it up here if so. */
  const onTakeKey = (key: string, otherwise: () => void) => {
    void getBoardCards([key]).then(([card]) => (card?.parked ? latestTake.current(card) : otherwise()), otherwise);
  };
  useConsoleMoves(
    board
      ? { pageKey: null, peekedKey: peeking?.key ?? null, projectsByKey, send, setPriority: setLevel, reload, onClosed: closed }
      : null,
  );
  useConsoleHost(
    board
      ? {
          cards: all,
          statuses: board.statuses,
          visibleKeys,
          paused: dragUnderway,
          onTake,
          onTakeKey,
          missingParked: holdsParked(board),
          onFiled: async (created) => {
            // A card filed under a type the board is hiding would vanish from the
            // board it was filed on. `filter` is current: the dialog is modal.
            changeFilter(revealType(filter, created.type));
            // Reloaded before the dialog navigates, so Back returns to a board
            // with the card drawn.
            await reload();
          },
          closePeek,
          openQueue: () => queue.current?.open(),
          openTrains: () => trains.current?.open(),
          filters: { filter: shown, projects: offered, onChange: changeFilter },
        }
      : null,
  );

  /* The console's `>queue` and `>trains` from another page land here with OPEN_QUEUE, OPEN_TRAINS or OPEN_TRAINS_AT (a project's key, for its line) in the
     location's state. Open the dialog once the board - and so its control - is drawn, then take the flag
     off the entry in the one navigation, so a reload (the browser keeps history.state across one), Back
     and a shared link do not open it again. */
  const boardDrawn = board !== null;
  useEffect(() => {
    const state = location.state as Record<string, unknown> | null;
    const wantsQueue = state?.[OPEN_QUEUE] === true;
    const trainsAt = typeof state?.[OPEN_TRAINS_AT] === 'string' ? (state[OPEN_TRAINS_AT] as string) : undefined;
    const wantsTrains = state?.[OPEN_TRAINS] === true || trainsAt !== undefined;
    if (!boardDrawn || (!wantsQueue && !wantsTrains)) return;
    if (wantsQueue) queue.current?.open();
    if (wantsTrains) trains.current?.open(trainsAt);
    navigate(location, { replace: true, state: withoutOpenTrains(withoutOpenQueue(location.state)) });
    // Keyed on the entry (`location.key`), so it runs once per entry that carries the flag.
  }, [boardDrawn, location.key]);

  /* A take, one render on: the fold has opened and the card is in the DOM. Focus
     it before the peek opens, so Modal records the card as its opener and gives
     focus back to it. A card a refresh took off the board in between still gets
     its peek. */
  useLayoutEffect(() => {
    if (!pending) return;

    const card = document.querySelector<HTMLElement>(`[data-issue-key="${CSS.escape(pending.key)}"]`);
    const lotBound = boundForLot(pending);
    // A card bound for the lot waits for the parked cards to land, and, where
    // it stands past its column's cut, for that column to be read whole.
    if (!card && lotBound && board && !error) {
      if (board.parkedCards === undefined) return;
      if (lot?.cells.some((cell) => cell.status.id === pending.statusId && cell.unloaded > 0)) {
        if (!fullColumns.has(pending.statusId)) setFullColumns((prev) => new Set(prev).add(pending.statusId));
        return;
      }
    }
    if (card) {
      const calm = window.matchMedia('(prefers-reduced-motion: reduce)').matches;
      card.focus({ preventScroll: true });
      // On the full board, to the top of a lot cell and not its middle: the lane
      // may still be growing, and a cell with no height yet has no middle. The
      // stacked board's section has no cell, and its top is under the sticky bar.
      const block = lotBound && !stacked ? 'start' : 'center';
      card.scrollIntoView({ block, inline: 'nearest', behavior: calm ? 'auto' : 'smooth' });
    }

    setPeeking(pending);
    setPending(null);
  }, [pending, board, error, fullColumns]);

  // An undo pressed anywhere moved a card this board is showing somewhere else.
  useEffect(() => onUndone(() => void reload()), [onUndone, reload]);

  if (error && !board) return <p className="text-danger">{error}</p>;
  if (!board) return <p className="text-muted">Loading…</p>;

  // The board as it now stands, for the card a peek was opened on: the peek
  // holds a snapshot, and the title, column and dates drawn should follow the
  // refresh. Keyed by key alone below, so the description is not fetched again.
  const peeked = peeking && (all.find((i) => i.key === peeking.key) ?? peeking);

  // useLoaded clears `error` on any board that lands, so a failed queue read
  // (the board itself still landing fine) has to be read off the answer's
  // own `queueError` instead - and only while the queue is being read, so a stale
  // queueError left over from before a press turned it off is not shown.
  const boardError = error ?? (queueing ? board.queueError ?? null : null);

  const onDragStart = ({ active }: DragStartEvent) => {
    stopLinger();
    setFound(null);
    setDragging(board.issues.find((card) => card.key === String(active.id)) ?? null);
  };

  const onDragOver = ({ over: target }: DragOverEvent) => {
    setOverCloud(target?.id === CLOUD);
    setOver(targetStatusId(target ? String(target.id) : null, board.issues));
  };

  const cancel = () => {
    setDragging(null);
    setOver(null);
    setOverCloud(false);
  };

  // Drawn in flow above the columns, only while a card is held and only when
  // there is a deferred column for it to go to.
  const cloud = dragging !== null && showCloud(board.statuses) ? <RemandCloud lit={overCloud} /> : null;

  /* The hide button: in the header row off the phone, inside the Filters
     section on it, so the phone's header keeps its one line. The phone names
     it in words, having no hover to show a tooltip. */
  const healthToggle = (
    <BoardHealthToggle
      named={isPhone}
      on={stripShown}
      onToggle={() => {
        const next = !stripShown;
        /* Shown again, the strip is mounted afresh and reads again, so it is
           once more still to come. */
        if (next) setStripSettled(false);
        setStripShown(next);
        writeStripShown(next);
      }}
    />
  );

  /* The phone's view switch: inside the Filters section while the board is
     stacked, and above the columns on the full board, so the way back is in
     sight with Filters closed. Only one of the two is ever drawn. */
  const viewToggle = (
    <button
      type="button"
      className="hatch-board-view-toggle"
      onClick={() => {
        const next: BoardView = stacked ? 'full' : 'stacked';
        setView(next);
        writeBoardView(next);
      }}
    >
      {stacked ? 'Full board' : 'Stacked view'}
    </button>
  );

  /* The queue's dialog is drawn outside the Filters section on a phone: Modal
     renders in place, and a dialog inside a hidden section would never show.
     The handle is the same one either way, so `>queue` finds it. */
  const queueControl = (
    <QueueControl
      cards={all}
      parkedElsewhere={holdsParked(board)}
      runners={runners}
      onTake={onTake}
      handle={queue}
      bare={isPhone}
      onOpenTrains={() => trains.current?.open()}
    />
  );
  /* The same for the merge trains: the dialog is drawn outside the Filters section on a phone. */
  const trainsControl = (
    <TrainsControl
      projects={projectsByKey}
      cards={all}
      parkedElsewhere={holdsParked(board)}
      onTake={onTake}
      handle={trains}
      bare={isPhone}
    />
  );

  return (
    <div
      className={`hatch-board-page${pinned ? ' hatch-board-page--pinned' : ''}`}
      data-strip={stripMark(stripShown, stripSettled)}
    >
      {/* The page names itself here rather than through PageHeader: the top bar
          is deliberately not a page heading, and the board is the one page whose
          visible title the operator asked to lose. */}
      <h1 className="hatch-visually-hidden">Board</h1>

      <BoardFilters
        filter={shown}
        onChange={changeFilter}
        assignees={assignees}
        projects={offered}
        scoped={scope.isScoped}
        cards={scoped}
        doneHorizonHours={board.doneHorizonHours ?? null}
        onBeforeOpen={() => navigate(location, { replace: true, state: withBoardFilter(location.state, shown) })}
        showing={visible.length + lotMatched.length}
        total={cards.filter((c) => !carriedKeys.has(c.key)).length + inLot.length}
        collapsed={isPhone}
        inSection={
          isPhone && (
            <>
              <div className="hatch-board-filters-group">
                <GoToWorkControl plan={goToWork} status={status} reload={reloadRunners} isPhone />
                {goToWork.mode !== 'loading' && (
                  <p className="hatch-go-to-work-note text-muted">
                    <GoToWorkStatus status={status} />
                    {goToWork.mode === 'none' && (
                      <>
                        {' '}
                        <GoToWorkNote plan={goToWork} />
                      </>
                    )}
                  </p>
                )}
              </div>
              <div className="hatch-board-filters-group">
                <QueueButton onOpen={() => queue.current?.open()} named />
                {!stacked && <FlowVizControl named on={flowViz} onToggle={() => setFlowViz((v) => !v)} />}
                <TrainsButton onOpen={() => trains.current?.open()} named />
                {healthToggle}
                {stacked && viewToggle}
              </div>
            </>
          )
        }
        trailing={
          !isPhone && (
            <>
              <GoToWorkControl plan={goToWork} status={status} reload={reloadRunners} isPhone={false} />
              {queueControl}
              {!stacked && <FlowVizControl on={flowViz} onToggle={() => setFlowViz((v) => !v)} />}
              {trainsControl}
              {healthToggle}
            </>
          )
        }
      />

      {isPhone && queueControl}
      {isPhone && trainsControl}

      {isPhone && !stacked && viewToggle}

      {stripShown && <BoardHealthStrip onSettled={onStripSettled} />}

      {boardError && <p className="text-danger">{boardError}</p>}

      {columns.length === 0 ? (
        <EmptyState message="This board has no columns yet." />
      ) : stacked ? (
        <DndContext
          sensors={sensors}
          collisionDetection={collisionDetection}
          onDragStart={onDragStart}
          onDragOver={onDragOver}
          onDragCancel={cancel}
          onDragEnd={(e) => void onDragEnd(e)}
        >
          {cloud}
          <div className="hatch-board hatch-board--stacked">
            {columns.map((status) => (
              <PhoneColumn
                key={status.id}
                status={status}
                cards={visible.filter((i) => i.statusId === status.id)}
                hidden={cards.filter((i) => i.statusId === status.id && !carriedKeys.has(i.key)).length - visible.filter((i) => i.statusId === status.id).length}
                filtering={isFiltering(shown)}
                found={found}
                dropping={dragging !== null && over === status.id}
                blocked={columnBlocked(status, dragging, projectsByKey)}
                wip={zoneIds.has(status.id) && tint !== null ? { text: wipText!, tint } : null}
                projectsByKey={projectsByKey}
                showProjectMark={showProjectMark}
                doneHorizonHours={board.doneHorizonHours ?? null}
                flow={flow.get(status.id)}
                normals={board.normals ?? []}
                at={board.at}
                statuses={board.statuses}
                stories={storiesByEpic}
                collapsedEpics={collapsedEpics}
                onToggleEpic={toggleEpic}
                awaiting={awaiting}
                trimmedByEpic={trimmedByEpic}
                {...leftOut(status)}
                onShowAll={() => setFullColumns((prev) => new Set(prev).add(status.id))}
              />
            ))}
            {lot && (
              <PhoneParkingLot
                lot={lot}
                open={lotOpen}
                onToggle={() => setLotOpen((was) => !was)}
                filtering={isFiltering(shown)}
                found={found}
                onPeek={peek}
                projectsByKey={projectsByKey}
                showProjectMark={showProjectMark}
                statuses={board.statuses}
                stories={storiesByEpic}
                collapsedEpics={collapsedEpics}
                onToggleEpic={toggleEpic}
                awaiting={awaiting}
                trimmedByEpic={trimmedByEpic}
                onShowAll={(statusId) => setFullColumns((prev) => new Set(prev).add(statusId))}
              />
            )}
          </div>

          <DragOverlay dropAnimation={null}>
            {dragging && (
              <CardPreview
                card={dragging}
                terminal={terminalOf(board.statuses, dragging.statusId)}
                project={showProjectMark ? (projectsByKey.get(dragging.projectKey) ?? null) : null}
                statuses={board.statuses}
                stories={storiesByEpic.get(dragging.key)}
                trimmed={trimmedByEpic.get(dragging.key) ?? 0}
                awaitsHuman={awaiting.has(dragging.key)}
              />
            )}
          </DragOverlay>
        </DndContext>
      ) : (
        <DndContext
          sensors={sensors}
          collisionDetection={collisionDetection}
          onDragStart={onDragStart}
          onDragOver={onDragOver}
          onDragCancel={cancel}
          onDragEnd={(e) => void onDragEnd(e)}
        >
          {cloud}
          <Callout.Group suspended={dragUnderway} onOpenChange={setHoveredKey}>
            <div
              className={`hatch-board${zone.length ? ' hatch-board--wip' : ''}${lot ? ' hatch-board--lot' : ''}${lot && lotOpen ? ' hatch-board--lot-open' : ''}`}
              style={{ gridTemplateColumns: columnTracks(columns, narrow) }}
            >
              <WipBands runs={zone} section={section} loads={loads} />
              {columns.map((status) => (
                <Column
                  key={status.id}
                  status={status}
                  narrow={narrow.has(status.id)}
                  cards={visible.filter((i) => i.statusId === status.id)}
                  hidden={cards.filter((i) => i.statusId === status.id && !carriedKeys.has(i.key)).length - visible.filter((i) => i.statusId === status.id).length}
                  filtering={isFiltering(shown)}
                  dropping={dragging !== null && over === status.id}
                  lit={previewing && over !== null && zoneIds.has(over) && zoneIds.has(status.id)}
                  blocked={columnBlocked(status, dragging, projectsByKey)}
                  tint={zoneIds.has(status.id) ? tint : null}
                  found={found}
                  onPeek={peek}
                  projectsByKey={projectsByKey}
                  showProjectMark={showProjectMark}
                  doneHorizonHours={board.doneHorizonHours ?? null}
                  flow={flow.get(status.id)}
                  normals={board.normals ?? []}
                  at={board.at}
                  rows={rows}
                  spots={spots}
                  statuses={board.statuses}
                  stories={storiesByEpic}
                  collapsedEpics={collapsedEpics}
                  onToggleEpic={toggleEpic}
                  awaiting={awaiting}
                  trimmedByEpic={trimmedByEpic}
                  {...leftOut(status)}
                  onShowAll={() => setFullColumns((prev) => new Set(prev).add(status.id))}
                />
              ))}
              {lot && (
                <ParkingLot
                  lot={lot}
                  open={lotOpen}
                  onToggle={() => setLotOpen((was) => !was)}
                  filtering={isFiltering(shown)}
                  found={found}
                  onPeek={peek}
                  projectsByKey={projectsByKey}
                  showProjectMark={showProjectMark}
                  statuses={board.statuses}
                  stories={storiesByEpic}
                  collapsedEpics={collapsedEpics}
                  onToggleEpic={toggleEpic}
                  awaiting={awaiting}
                  trimmedByEpic={trimmedByEpic}
                  onShowAll={(statusId) => setFullColumns((prev) => new Set(prev).add(statusId))}
                />
              )}
            </div>
          </Callout.Group>

          {/* Beside the board, never in it: a filter on an ancestor (dimmed
              cards carry one) becomes the containing block of a fixed child. */}
          <FlowArrows edges={edges} />

          {/* The card that follows the cursor. dnd-kit's sortable leaves the
              original in place and dims it, which by itself reads as a board
              that did not notice the drag - this is the half that moves. */}
          <DragOverlay dropAnimation={null}>
            {dragging && (
              <CardPreview
                card={dragging}
                terminal={terminalOf(board.statuses, dragging.statusId)}
                project={showProjectMark ? (projectsByKey.get(dragging.projectKey) ?? null) : null}
                statuses={board.statuses}
                stories={storiesByEpic.get(dragging.key)}
                trimmed={trimmedByEpic.get(dragging.key) ?? 0}
                awaitsHuman={awaiting.has(dragging.key)}
              />
            )}
          </DragOverlay>
        </DndContext>
      )}

      <IssuePeek
        card={peeked}
        status={peeked ? board.statuses.find((s) => s.id === peeked.statusId) : undefined}
        statuses={board.statuses}
        directory={directory}
        humanBelow={peeked ? humanWorkBeneath(scoped, board.statuses, peeked.key) : []}
        cards={scopedByKey}
        project={peeked && showProjectMark ? (projectsByKey.get(peeked.projectKey) ?? null) : null}
        projectsByKey={projectsByKey}
        onExpedited={() => void reload()}
        onPriority={setLevel}
        onMove={async (key, statusId) => {
          await send(key, statusId);
        }}
        onRemand={offerRemand}
        onSplit={(key) => askSplit({ key, marked: !!peeked?.splitAskedAt })}
        onDelete={remove}
        onClose={closePeek}
        reread={splits}
      />

      <CloseSubtreeDialog
        offer={closing.offer}
        busy={closing.busy}
        error={closing.error}
        failures={closing.failures}
        onConfirm={closing.confirm}
        onClose={closing.close}
      />

      <RemandDialog
        offer={remanding.offer}
        busy={remanding.busy}
        error={remanding.error}
        onChoose={remanding.choose}
        onConfirm={remanding.confirm}
        onClose={remanding.close}
      />

      {/* After the peek, so Escape closes this first and leaves the peek under it. */}
      <SplitDialog split={splitting} deferred={deferredNames(board.statuses)} canAsk={directory?.me?.kind === 'person'} />

      <WipOverrideDialog
        asking={wip.asking}
        busy={wip.busy}
        error={wip.error}
        onConfirm={wip.confirm}
        onClose={wip.close}
      />

      <ContributionMoveDialog
        asking={contributionMove.asking}
        busy={contributionMove.busy}
        error={contributionMove.error}
        onConfirm={contributionMove.confirm}
        onClose={contributionMove.close}
      />
    </div>
  );
}

/** The confirm a placement raises, or null: the card as the board holds it
    before the repaint, into the column it was placed in. */
/**
 * The cloud a card is dropped on to remand it to a dream. A droppable of its
 * own, id `CLOUD`, that is no column: dropping on it moves nothing and asks
 * first - see lib/remand.ts. It lights the way a column's drop label does
 * while the drag is over it.
 */
function RemandCloud({ lit }: { lit: boolean }) {
  const { setNodeRef } = useDroppable({ id: CLOUD });

  return (
    <div ref={setNodeRef} className={`hatch-remand-cloud${lit ? ' lit' : ''}`}>
      Remand to a dream
    </div>
  );
}

function contributionSentence(board: Board, placed: Placement): string | null {
  const card = board.issues.find((i) => i.key === placed.key);
  const target = board.statuses.find((s) => s.id === placed.statusId);
  return card && target ? confirmMove(target, card) : null;
}

/** Whether the board read left parked cards out of the columns. */
const holdsParked = (board: Board): boolean => (board.parkedCounts?.length ?? 0) > 0;

const terminalOf = (statuses: Status[], statusId: number) =>
  statuses.find((s) => s.id === statusId)?.isTerminal ?? false;

const NO_TRIMMED = new Map<string, number>();

/**
 * One column, and the fold that keeps it honest.
 *
 * An issue whose ready date has not arrived is real work that cannot be started
 * yet - next August's certificate renewal, filed the day the certificate was
 * bought. Left in place it pushes this week's work off the screen; deleted from
 * the view entirely it becomes a ticket nobody can find, which is a ticket
 * somebody files twice. So it is folded: counted in the header, one click away.
 *
 * The fold is the browser's alone. The API hands over every card (BoardDto), so
 * a script - or Claude - sees the whole board and does its own filtering.
 */
export function Column({
  status,
  narrow,
  cards,
  hidden,
  filtering,
  dropping,
  lit,
  blocked,
  tint,
  found,
  onPeek,
  projectsByKey,
  showProjectMark,
  doneHorizonHours,
  flow,
  normals,
  at,
  rows,
  spots,
  statuses,
  stories,
  collapsedEpics,
  onToggleEpic,
  awaiting,
  trimmedByEpic = NO_TRIMMED,
  unloaded = 0,
  total = 0,
  onShowAll,
}: {
  status: Status;
  /** The column shows no card and is drawn at half width. */
  narrow: boolean;
  cards: LineageCard[];
  /** How many of this column's cards the filter is holding back. */
  hidden: number;
  filtering: boolean;
  /** A drag is in progress and this is the column it would land in. */
  dropping: boolean;
  /** A counted card is being dragged over some column of this one's WIP
      section - every column in the section lights together, not just the one
      under the pointer. */
  lit: boolean;
  /** Why the card in hand could not land here, or null where it could. A
      blocked column takes no drop at all (its own `useDroppable` is
      disabled, which is what keeps it out of aim.ts's candidates) and never
      wears the dropping/lit highlight, even where it shares a WIP run with
      the column actually under the pointer. */
  blocked: string | null;
  /** This column's tightness where it is in the WIP section, null where it
      is not. */
  tint: Tightness | null;
  /** The key of the card the console found, on any column. */
  found: string | null;
  onPeek: (card: IssueCard) => void;
  projectsByKey: Map<string, Project>;
  showProjectMark: boolean;
  /** The board's done-fold horizon, or null where the fold is off. */
  doneHorizonHours: number | null;
  /** The column's part in the flow, for the icon a winter look sets where its dot stands. */
  flow?: FlowRole;
  /** Each column's normal stay, for the chip on a card the server calls aged. */
  normals: ColumnNormal[];
  /** The server's clock at the read, which the time in a column is worked out against. */
  at: string | undefined;
  /** Flow-viz's own queue, keyed by issue key - null while it is off. See
      lib/queue.ts's `flowBand`. */
  rows: Map<string, QueueEntry> | null;
  /** What the hovered band's spotlight makes of each card, by key - empty
      when none is hovered. See lib/spotlight.ts. */
  spots: Map<string, Spot>;
  /** Every status, for the colour and name of each story dot an epic carries. */
  statuses: Status[];
  /** Each epic's carried stories by epic key; an epic with none has no entry. */
  stories: Map<string, IssueCard[]>;
  /** The keys of the epics whose stories are folded away. */
  collapsedEpics: Set<string>;
  /** Fold or unfold one epic's stories. */
  onToggleEpic: (key: string) => void;
  /** The keys of the cards with open human work beneath them - they wear the border. */
  awaiting: Set<string>;
  /** Each epic's stories the limited read left out, by epic key; none has no entry. */
  trimmedByEpic?: Map<string, number>;
  /** How many of this column's cards the limited read left out - 0 where none, or where the read was not limited. */
  unloaded?: number;
  /** What the column holds in all, which "Show all" names. Meaningful only where `unloaded` is above 0. */
  total?: number;
  /** Press "Show all": read every card the column holds. */
  onShowAll?: () => void;
}) {
  const [showWaiting, setShowWaiting] = useState(false);

  // Its own droppable as well as a sortable context, and on the whole section
  // rather than just the cards area: aim.ts finds the target column by asking
  // which one the pointer is inside, and the heading and the empty space below
  // the last card have to answer that the same way the cards do, or a drop
  // over either reads as over no column at all.
  const { setNodeRef } = useDroppable({ id: columnDroppableId(status.id), disabled: blocked !== null });

  // Read once per render rather than per card, so a column cannot straddle
  // midnight and draw two different todays.
  const now = new Date();

  // Nothing is folded away in a terminal column. Work that shipped shipped,
  // whatever date was once on it, and hiding a done card behind "not ready yet"
  // would be the board arguing with what the operator just did.
  const waiting = status.isTerminal ? [] : cards.filter((c) => isWaiting(c.readyAt, now));
  const workable = cards.filter((c) => !waiting.includes(c));

  // The found card is folded away: open the fold, so there is a card to ring.
  // Adjusted during render, as IssuePeek does. It stays open once `found`
  // clears, because the fold is the operator's.
  if (found && !showWaiting && waiting.some((c) => c.key === found)) setShowWaiting(true);
  const shown = showWaiting ? [...workable, ...waiting] : workable;

  // Counted over `cards` and not over `shown`: the card that is owed an answer
  // is exactly the one that may be folded away behind `+N waiting`, and a
  // header that went quiet when the fold closed would hide the thing it exists
  // to point at.
  const asking = askingCount(cards);

  return (
    <section
      className={`hatch-column${narrow ? ' hatch-column--narrow' : ''}${(dropping || lit) && !blocked ? ' dropping' : ''}${tint ? ` hatch-column--wip hatch-wip-${tint}` : ''}`}
      style={statusVars(status.color)}
      ref={setNodeRef}
    >
      <header className="hatch-column-head">
        <ColumnHead
          status={status}
          count={filtering ? workable.length : workable.length + unloaded}
          asking={asking}
          doneHorizonHours={doneHorizonHours}
          flow={flow}
        />
      </header>

      <div className="hatch-column-cards">
        {/* Only the cards actually drawn: dnd-kit sorts the ids it is given, and
            an id with nothing on screen behind it is a gap a drag falls into. */}
        <SortableContext items={shown.map((c) => c.key)} strategy={verticalListSortingStrategy}>
          {shown.map((card) => {
            const project = showProjectMark ? (projectsByKey.get(card.projectKey) ?? null) : null;
            return (
              <BoardCard
                key={card.key}
                card={card}
                depth={card.depth}
                waiting={waiting.includes(card)}
                terminal={status.isTerminal}
                age={cardAge(card, status, normals, at)}
                found={found === card.key}
                onPeek={onPeek}
                project={project}
                band={rows ? flowBand(rows.get(card.key), card) : undefined}
                sentence={rows ? flowSentence(rows.get(card.key), card) : undefined}
                spot={spots.get(card.key)}
                statuses={statuses}
                stories={stories.get(card.key)}
                trimmed={trimmedByEpic.get(card.key) ?? 0}
                collapsed={collapsedEpics.has(card.key)}
                onToggle={onToggleEpic}
                awaitsHuman={awaiting.has(card.key)}
              />
            );
          })}
        </SortableContext>

        {waiting.length > 0 && (
          <button type="button" className="hatch-column-fold" onClick={() => setShowWaiting(!showWaiting)}>
            {showWaiting ? 'Hide' : `+ ${waiting.length}`} waiting
          </button>
        )}

        {/* Said out loud, because a short column and a filtered column look
            identical otherwise - and a card that is not where it was left is
            the fastest way to distrust a board. */}
        {filtering && hidden > 0 && <p className="hatch-column-hidden">{hidden} hidden by the filter</p>}
        <ShowAll unloaded={unloaded} total={total} filtering={filtering} onShowAll={onShowAll} />
      </div>

      {/* The drop target, drawn in the column's own colour so the answer to
          "what am I moving this into" is the same colour as the column heading
          rather than a generic outline. */}
      {dropping && !blocked && <div className="hatch-column-drop">{status.name}</div>}
    </section>
  );
}

/**
 * One column, stacked (AC1). The same `waiting`/`workable`/`shown`/`asking`
 * logic `Column` already has, copied rather than shared so the desk's own
 * render gets no new branch in it, with three differences the stacked layout
 * asks for: a `<details>` instead of a `<section>`, collapsible with a press
 * on its sticky `<summary>`; `open` seeded once from `startsCollapsed` and
 * held in its own state rather than re-derived every render, so a poll
 * landing while a column is open never re-closes it; and no
 * `useDroppable`/`dropping`/`lit` at all - there is no cross-column drop
 * target in this layout (AC3), only a reorder within one column's own
 * `SortableContext`.
 */
export function PhoneColumn({
  status,
  cards,
  hidden,
  filtering,
  found,
  dropping,
  blocked,
  wip,
  projectsByKey,
  showProjectMark,
  doneHorizonHours,
  flow,
  normals,
  at,
  statuses,
  stories,
  collapsedEpics,
  onToggleEpic,
  awaiting,
  trimmedByEpic = NO_TRIMMED,
  unloaded = 0,
  total = 0,
  onShowAll,
}: {
  status: Status;
  cards: LineageCard[];
  /** How many of this column's cards the filter is holding back. */
  hidden: number;
  filtering: boolean;
  /** The key of the card the console found, on any column. */
  found: string | null;
  /** A card in hand is over this column. */
  dropping: boolean;
  /** Why the card in hand could not land here, or null where it could. A
      blocked column's droppable is disabled, so it takes no drop. */
  blocked: string | null;
  /** This column's share of the WIP section's own sentence, or null where it
      is not in one - AC5: no band here, the header says it instead. */
  wip: { text: string; tint: Tightness } | null;
  projectsByKey: Map<string, Project>;
  showProjectMark: boolean;
  /** The board's done-fold horizon, or null where the fold is off. */
  doneHorizonHours: number | null;
  /** The column's part in the flow, for the icon a winter look sets where its dot stands. */
  flow?: FlowRole;
  /** Each column's normal stay, for the chip on a card the server calls aged. */
  normals: ColumnNormal[];
  /** The server's clock at the read, which the time in a column is worked out against. */
  at: string | undefined;
  /** Every status, for the colour and name of each story dot an epic carries. */
  statuses: Status[];
  /** Each epic's carried stories by epic key; an epic with none has no entry. */
  stories: Map<string, IssueCard[]>;
  /** The keys of the epics whose stories are folded away. */
  collapsedEpics: Set<string>;
  /** Fold or unfold one epic's stories. */
  onToggleEpic: (key: string) => void;
  /** The keys of the cards with open human work beneath them - they wear the border. */
  awaiting: Set<string>;
  /** Each epic's stories the limited read left out, by epic key; none has no entry. */
  trimmedByEpic?: Map<string, number>;
  /** How many of this column's cards the limited read left out - 0 where none, or where the read was not limited. */
  unloaded?: number;
  /** What the column holds in all, which "Show all" names. Meaningful only where `unloaded` is above 0. */
  total?: number;
  /** Press "Show all": read every card the column holds. */
  onShowAll?: () => void;
}) {
  const [showWaiting, setShowWaiting] = useState(false);
  const [open, setOpen] = useState(() => !startsCollapsed(status));

  // Its own droppable, on the whole <details> - the heading too, so a folded
  // column still takes a drop. aim.ts names the column the pointer is inside
  // before it looks at a card, and with none registered here a card dragged on
  // a phone followed the finger and could never land.
  const { setNodeRef } = useDroppable({ id: columnDroppableId(status.id), disabled: blocked !== null });

  const now = new Date();

  const waiting = status.isTerminal ? [] : cards.filter((c) => isWaiting(c.readyAt, now));
  const workable = cards.filter((c) => !waiting.includes(c));

  if (found && !showWaiting && waiting.some((c) => c.key === found)) setShowWaiting(true);
  const shown = showWaiting ? [...workable, ...waiting] : workable;

  const asking = askingCount(cards);

  return (
    <details
      className={`hatch-column${dropping && !blocked ? ' dropping' : ''}`}
      style={statusVars(status.color)}
      ref={setNodeRef}
      open={open}
      onToggle={(e) => setOpen(e.currentTarget.open)}
    >
      <summary className="hatch-column-head">
        <ColumnHead
          status={status}
          count={filtering ? workable.length : workable.length + unloaded}
          asking={asking}
          doneHorizonHours={doneHorizonHours}
          flow={flow}
        />
        {wip && <span className={`hatch-column-wip-note hatch-wip-${wip.tint}`}>{wip.text}</span>}
      </summary>

      <div className="hatch-column-cards">
        <SortableContext items={shown.map((c) => c.key)} strategy={verticalListSortingStrategy}>
          {shown.map((card) => {
            const project = showProjectMark ? (projectsByKey.get(card.projectKey) ?? null) : null;
            return (
              <BoardCard
                key={card.key}
                card={card}
                depth={card.depth}
                waiting={waiting.includes(card)}
                terminal={status.isTerminal}
                age={cardAge(card, status, normals, at)}
                found={found === card.key}
                project={project}
                statuses={statuses}
                stories={stories.get(card.key)}
                trimmed={trimmedByEpic.get(card.key) ?? 0}
                collapsed={collapsedEpics.has(card.key)}
                onToggle={onToggleEpic}
                awaitsHuman={awaiting.has(card.key)}
              />
            );
          })}
        </SortableContext>

        {waiting.length > 0 && (
          <button type="button" className="hatch-column-fold" onClick={() => setShowWaiting(!showWaiting)}>
            {showWaiting ? 'Hide' : `+ ${waiting.length}`} waiting
          </button>
        )}

        {filtering && hidden > 0 && <p className="hatch-column-hidden">{hidden} hidden by the filter</p>}
        <ShowAll unloaded={unloaded} total={total} filtering={filtering} onShowAll={onShowAll} />
      </div>
    </details>
  );
}
