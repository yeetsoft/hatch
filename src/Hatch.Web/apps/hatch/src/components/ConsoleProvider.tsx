import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { Button, ModalRow, useTheme } from '@hatch/ui';
import { getAssignees, getBoard, setPreApproval, setPriority } from '../api/client';
import type { CommandContext, CommandEnv, IssueView } from '../lib/consoleCommands';
import { consoleSource } from '../lib/consoleSource';
import { filingSource } from '../lib/filingSource';
import { focusedIssueKey, issueInView } from '../lib/issueInView';
import { closeSlot, openAnother, openFirst, slotOrder } from '../lib/newIssueSlots';
import { ASK_ABOUT } from '../lib/assistantPanel';
import { ASSISTANT_ROW, BOARD, HOME } from '../lib/nav';
import { OPEN_QUEUE, OPEN_TRAINS, scopedPath } from '../lib/scope';
import {
  currentPlatform,
  isGoToShortcut,
  isHelpShortcut,
  isMacCaretChord,
  isNewIssueShortcut,
  isPrintShortcut,
  isTypingTarget,
} from '../lib/shortcuts';
import { ConsoleContext, IssueInViewContext } from '../lib/useConsole';
import type { ConsoleControl, ConsoleHost, HeldMoves } from '../lib/useConsole';
import { useAssistantPanel } from '../lib/useAssistantPanel';
import { matchesWidePanel } from '../lib/viewport';
import { useCloseSubtree } from '../lib/useCloseSubtree';
import { useMe } from '../lib/useMe';
import { useCanAddDialog } from '../lib/useCanAddDialog';
import { useScope } from '../lib/useScope';
import type { CloseOffer } from '../lib/closeSubtree';
import type { AssigneeDirectory, Issue, IssueCard, Status } from '../types';
import { NewIssueDialog } from './NewIssueDialog';
import type { FilePress } from './NewIssueDialog';
import { OmniBar } from './OmniBar';
import type { MoveOutcome, SetChange } from './OmniBar';

/** The marker on the board's peek, which the console may open over. */
export const CONSOLE_OVER = 'data-console-over';

/** Whether a dialog other than the peek is open: the console is one to
    everything else, and nothing opens over a form that is being filled in. The
    peek is found by the mark on its body, since Modal draws the panel and takes
    no attributes of its own. */
function dialogOpen(): boolean {
  return [...document.querySelectorAll('[aria-modal="true"]')].some(
    (panel) => !panel.querySelector(`[${CONSOLE_OVER}]`),
  );
}

/**
 * `/` opens the console from every page.
 *
 * Above <Routes>, so one listener serves them all. The board is the one page
 * that holds the issues already, and it offers them as the console's host: a
 * take there rings the card and peeks it. Anywhere else there is no host, so the
 * console reads nothing when it opens: its rows come from the projects' numbers
 * and, after a pause in typing, one lookup (see OmniBar). A take opens the
 * issue's page with the scope kept.
 *
 * The New issue dialog is mounted here, once, over every page, so what was typed
 * in it and the type last filed survive a change of page. On the board it is fed
 * from the host: the board's cards as parent choices, its columns, the projects
 * its filter offers and its filter's project as the default; and after a filing
 * the host's `onFiled` runs before any change of page. Off the board it is fed
 * from the tab's scope, and reads the board for its parent choices and columns -
 * that read belongs to the dialog. Filing with "File and open" opens the new
 * issue's page.
 *
 * A page that can move issues - the board, and the issue page - registers that
 * too, and the console then offers Status for the issue in view: the page's own,
 * else the peeked card, else the card focused when `/` was pressed. The move is
 * the page's own `send`, so a refusal, a full WIP section and a contribution
 * about to be merged answer as they do from the status bar; and what the move
 * offers to close under it is asked inline, by the console, rather than in the
 * dialog the page would have opened.
 *
 * `c` opens the New issue dialog from every page, and the top bar's button and
 * the console's `>new` do the same.
 *
 * `?` opens the same console with `?` already in the prompt, which is its help
 * list. Backspace then empties the prompt, as it would had `?` been typed.
 *
 * ⌘P (Ctrl+P off a Mac, and either on every platform) opens it too, in place of
 * the browser's print dialog, and from a text field as well; pressed again with
 * the console open it prints, through the same path as `>print`. On a Mac,
 * Ctrl+P in a text field is the caret key and is left alone.
 *
 * `/` and `?` are left alone where text is being typed; all three, under any
 * dialog but the board's peek, and mid-drag - and then ⌘P prints as it always
 * did. preventDefault keeps the key out of the prompt and Firefox's find bar
 * shut.
 */
export function ConsoleProvider({ children }: { children: ReactNode }) {
  const navigate = useNavigate();
  const { pathname } = useLocation();
  const { isAdmin } = useMe();
  const { setChoice } = useTheme();
  const assistantPanel = useAssistantPanel();
  const scope = useScope();
  const [open, setOpen] = useState(false);
  /** How the console was opened: what the prompt starts with (`?` on help, else
      empty), and whether the print chord did it, which the footer then says. */
  const [opened, setOpened] = useState<{ query: '' | '?'; byPrint: boolean }>({ query: '', byPrint: false });
  const [host, setHostState] = useState<ConsoleHost | null>(null);
  /** The issues the New issue dialog offers as parents, read off the board. */
  const [candidates, setCandidates] = useState<IssueCard[]>([]);
  // The columns from the same read, for the dialog's "Starts in" off the board.
  const [filingStatuses, setFilingStatuses] = useState<Status[]>([]);
  const [moves, setMoves] = useState<HeldMoves | null>(null);
  /** `moves` as of now, for what is called outside a render. */
  const held = useRef<HeldMoves | null>(null);
  useEffect(() => {
    held.current = moves;
  }, [moves]);
  /** The card that had keyboard focus as `/` was pressed, before the prompt took it. */
  const [focusedKey, setFocusedKey] = useState<string | null>(null);
  /** The board card last looked at - focused, or peeked - surviving both a
      peek's close and a click (the bar entry's own) stealing focus away from a
      card: "who had it last" is not "who has it now". Feeds the Assistant
      panel's issueInView, not the console's own focusedKey above, which is
      captured once as `/` opens it and is a different thing. */
  const [stickyBoardKey, setStickyBoardKey] = useState<string | null>(null);
  // Mounted unconditionally - independent of whether the console is open.
  useEffect(() => {
    const onFocusIn = (e: FocusEvent) => {
      const key = focusedIssueKey(e.target as Element | null);
      if (key !== null) setStickyBoardKey(key);
    };
    document.addEventListener('focusin', onFocusIn);
    return () => document.removeEventListener('focusin', onFocusIn);
  }, []);
  // A peek's card becomes the sticky one the moment it opens; closing it
  // (`peekedKey` back to null) leaves the sticky value alone.
  useEffect(() => {
    if (moves?.peekedKey) setStickyBoardKey(moves.peekedKey);
  }, [moves?.peekedKey]);
  /** The New issue dialogs that are open, by slot, in the order they were opened. */
  const [slots, setSlots] = useState<number[]>([]);
  const filing = slots.length > 0;
  const [printing, setPrinting] = useState(false);
  const [directory, setDirectory] = useState<AssigneeDirectory | null>(null);
  const directoryRead = useRef(false);

  /* What the top bar's button and `c` call. It reads the latest `fileNew`
     through a ref, so `control` never changes and the pages that hold it do not
     render again when the host does. */
  const filer = useRef<() => void>(() => {});
  const control = useMemo<ConsoleControl>(
    () => ({
      setHost: setHostState,
      setMoves,
      newIssue: () => filer.current(),
    }),
    [],
  );
  const paused = host?.paused ?? false;
  const hosted = host !== null;
  // Leaving the board (the only ConsoleHost) drops the memory of what was last
  // looked at; a later visit starts clean.
  useEffect(() => {
    if (!hosted) setStickyBoardKey(null);
  }, [hosted]);

  /* The host as of now, for a filing that finishes after the page has changed. */
  const hostRef = useRef<ConsoleHost | null>(null);
  useEffect(() => {
    hostRef.current = host;
  }, [host]);

  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      if (paused || e.defaultPrevented) return;
      const help = isHelpShortcut(e);
      const print = isPrintShortcut(e);
      if (!help && !print && !isGoToShortcut(e)) return;
      const target = document.activeElement as HTMLElement | null;
      if (print) {
        // A text field answers the print chord too, except where a Mac's Ctrl+P
        // is its own: the caret up a line.
        if (isTypingTarget(target) && isMacCaretChord(e, currentPlatform())) return;
      } else if (isTypingTarget(target)) return;
      if (dialogOpen()) return;

      // Only here, past every refusal above: a chord the console leaves alone
      // still reaches the browser, and prints.
      e.preventDefault();
      setFocusedKey(focusedIssueKey(document.activeElement));
      setOpened({ query: help ? '?' : '', byPrint: print });
      setOpen(true);
    };

    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [paused]);

  // `c` opens the New issue dialog from every page, on the same terms as Undo
  // on the board: not while somebody types, not with a modifier (the shortcut
  // test), not mid-drag, and not under any dialog - the peek and the console
  // included, which is why this is not `dialogOpen()`. It prevents the key's
  // default so the letter does not land in the title box, which is autofocused
  // on a desk with a mouse.
  useEffect(() => {
    if (paused) return;

    const onKeyDown = (e: KeyboardEvent) => {
      if (!isNewIssueShortcut(e) || e.defaultPrevented) return;
      if (isTypingTarget(document.activeElement as HTMLElement | null)) return;
      if (document.querySelector('[aria-modal="true"]')) return;

      e.preventDefault();
      filer.current();
    };

    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
  }, [paused]);

  // The page that offered its issues went away while the console was open - the
  // board was left by the browser's Back, say: close rather than list a board
  // that is no longer there.
  const wasHosted = useRef(false);
  useEffect(() => {
    if (wasHosted.current && !hosted) setOpen(false);
    wasHosted.current = hosted;
  }, [hosted]);

  // Off the board, the console itself reads nothing. The New issue dialog needs
  // the board's issues as parent candidates, so it reads them when it opens. A
  // dialog closed before the read answers ignores the answer.
  const reading = filing && (!hosted || (host?.missingParked ?? false));
  useEffect(() => {
    if (!reading) return;

    let live = true;
    getBoard().then(
      (board) => {
        if (!live) return;
        setCandidates(board.issues);
        setFilingStatuses(board.statuses);
      },
      () => {
        if (!live) return;
        setCandidates([]);
        setFilingStatuses([]);
      },
    );
    return () => {
      live = false;
    };
  }, [reading]);

  // The assignee directory, read when the console opens or hands over to the
  // New issue dialog, and kept for the next time. The dialog draws its choices
  // from it; the console reads who the caller is, to offer Priority and
  // Pre-approval to a person.
  useEffect(() => {
    if (!open && !filing) return;
    if (directoryRead.current) return;
    directoryRead.current = true;
    getAssignees().then(setDirectory).catch(() => {
      // And without the directory: every control still draws, as on the board,
      // and the console offers nothing it cannot be sure the caller may do.
      directoryRead.current = false;
    });
  }, [open, filing]);

  const close = useCallback(() => setOpen(false), []);

  /* The question after a move: the same hook the pages use, over the registered
     page's own reload and bookkeeping through wrappers that never change. */
  const reload = useCallback(() => held.current?.reload() ?? Promise.resolve(), []);
  const closed = useCallback((offer: CloseOffer, changed: string[]) => held.current?.onClosed(offer, changed), []);
  const closing = useCloseSubtree(reload, closed);
  const { close: dropQuestion } = closing;
  // A question left standing when the console goes is not asked again next time.
  useEffect(() => {
    if (!open) dropQuestion();
  }, [open, dropQuestion]);

  const { cards, statuses } = consoleSource(host, moves);
  const viewKey = moves
    ? issueInView({
        pageKey: moves.pageKey,
        peekedKey: moves.peekedKey,
        focusedKey: open ? focusedKey : null,
      })
    : null;
  const view = useMemo<IssueView | null>(() => {
    const card = viewKey === null ? undefined : cards.find((c) => c.key === viewKey);
    if (!card || !moves) return null;
    return {
      card,
      statuses,
      project: moves.projectsByKey.get(card.projectKey) ?? null,
    };
  }, [viewKey, cards, statuses, moves]);

  /* What the Assistant panel offers to ask about: an issue page's own key
     always wins, matching viewKey's own precedence above; off the board and
     off an issue page there is nothing to be sticky about, so it is null. */
  const liveViewKey = moves?.pageKey ?? (hosted ? stickyBoardKey : null);

  const onMove = async (key: string, statusId: number): Promise<MoveOutcome> => {
    if (!held.current) return 'moved';
    let offered = false;
    const result = await held.current.send(key, statusId, (offer) => {
      offered = offer !== null;
      closing.ask(offer);
    });
    return result === 'asked' ? 'asked' : offered ? 'offered' : 'moved';
  };

  /* The write the screen's own control sends, then the page's own reload, so
     the console and the mouse cannot disagree about what the issue is now. A
     page with its own priority path (the board) repaints and reloads itself. */
  const onSet = async (key: string, change: SetChange): Promise<void> => {
    if (change.kind === 'priority') {
      const own = held.current?.setPriority;
      if (own) {
        await own(key, change.level);
        return;
      }
      await setPriority(key, change.level);
    } else await setPreApproval(key, change.level);
    await held.current?.reload();
  };

  // Ask the Assistant: the peek goes, the docked panel opens on a new
  // conversation about the card in view, and the page stays where it is. In a
  // window too narrow to dock it, the Assistant page opens instead and offers
  // to ask about the card.
  const onAskAssistant = () => {
    setOpen(false);
    host?.closePeek();
    const key = view?.card.key ?? null;
    if (matchesWidePanel()) assistantPanel.openFor(key);
    else navigate(scopedPath(ASSISTANT_ROW.to, scope.keys), key === null ? undefined : { state: { [ASK_ABOUT]: key } });
  };

  const onTake = (card: IssueCard) => {
    setOpen(false);
    if (host) host.onTake(card);
    else navigate(scopedPath(`/issues/${card.key}`, scope.keys));
  };

  // A key the page holds no card for: its page, unless the host can bring the
  // card up - the board reads it, and rings it where it is parked.
  const onTakeKey = (key: string) => {
    setOpen(false);
    const toPage = () => navigate(scopedPath(`/issues/${key}`, scope.keys));
    if (host?.onTakeKey) host.onTakeKey(key, toPage);
    else toPage();
  };

  const onSearch = (path: string) => {
    setOpen(false);
    navigate(path);
  };

  // The print dialog opens from an effect, which runs once React has taken the
  // console off the page: a `window.print()` inside the command would run first
  // and print the console too.
  useEffect(() => {
    if (!printing || open) return;
    setPrinting(false);
    window.print();
  }, [printing, open]);

  const feed = filingSource(host, { candidates, statuses: filingStatuses }, scope);

  const canSet = directory?.me?.kind === 'person';
  const filters = host?.filters;
  const commandContext = useMemo<CommandContext>(
    () => ({ isAdmin, pathname, view, canSet, filters }),
    [isAdmin, pathname, view, canSet, filters],
  );

  // New issue: the dialog, whatever the page. The top bar's button and `c`
  // reach it through `filer`, the console's `>new` directly. Nothing of the
  // dialog is reset here: a draft left by closing it is still there. With one
  // open this does nothing: another is the button beside it.
  const fileNew = () => {
    if (filing) return;
    // A second filing off the board must not show the first one's parents while
    // this read lands.
    setCandidates([]);
    setFilingStatuses([]);
    setSlots(openFirst);
  };
  const canAdd = useCanAddDialog(slots.length);
  useEffect(() => {
    filer.current = fileNew;
  });

  // What a command that closes the console runs against. The prompt has already
  // given focus back, so a theme change leaves the person where they were; a
  // page change then takes them away from it.
  const env: Pick<
    CommandEnv,
    'go' | 'setTheme' | 'changeFilter' | 'newIssue' | 'openQueue' | 'openTrains' | 'print' | 'askAssistant'
  > = {
    print: () => setPrinting(true),
    go: (path) => navigate(scopedPath(path, scope.keys)),
    setTheme: setChoice,
    // Off the board there is no host, so land on the board with the flag it
    // opens the queue on. On `/` with the board still loading that is the
    // same page: replace, so Back is not handed a duplicate entry.
    openQueue: () =>
      host
        ? host.openQueue()
        : navigate(scopedPath(BOARD, scope.keys), { replace: pathname === HOME || pathname === BOARD, state: { [OPEN_QUEUE]: true } }),
    openTrains: () =>
      host
        ? host.openTrains()
        : navigate(scopedPath(BOARD, scope.keys), { replace: pathname === HOME || pathname === BOARD, state: { [OPEN_TRAINS]: true } }),
    changeFilter: (next) => host?.filters.onChange(next),
    newIssue: fileNew,
    askAssistant: onAskAssistant,
  };

  // Each dialog's filing, the same whichever of them filed it: the host's own step first - the board
  // reveals a type its filter hides and reloads - so Back returns to a board with the card drawn. The
  // host is read as of now: one that left mid-filing is simply not asked, and the navigation still
  // happens. The others stay open over the new page.
  const onCreated = async (created: Issue, press: FilePress) => {
    try {
      await hostRef.current?.onFiled(created);
    } finally {
      if (press === 'open') navigate(scopedPath(`/issues/${created.key}`, scope.keys));
    }
  };

  return (
    <ConsoleContext.Provider value={control}>
      <IssueInViewContext.Provider value={liveViewKey}>
        {children}
        {open && (
          <OmniBar
            initialQuery={opened.query}
            openedByPrint={opened.byPrint}
            cards={cards}
            statuses={statuses}
            visibleKeys={host ? host.visibleKeys : null}
            scopeKeys={scope.keys}
            projects={scope.projects}
            allProjects={scope.allProjects}
            scopeIds={scope.ids}
            onTake={onTake}
            onTakeKey={onTakeKey}
            onSearch={onSearch}
            commandContext={commandContext}
            env={env}
            closing={closing}
            onMove={onMove}
            onSet={onSet}
            onClose={close}
          />
        )}
        <ModalRow
          open={filing}
          onScrimClick={slots.length === 1 ? () => setSlots(closeSlot(slots, slots[0])) : undefined}
          after={
            canAdd ? (
              <Button className="hatch-newissue-another" onClick={() => setSlots(openAnother)}>
                Another new issue
              </Button>
            ) : null
          }
        >
          {slotOrder(slots).map((slot) => (
            <NewIssueDialog
              key={slot}
              open={slots.includes(slot)}
              projects={feed.projects}
              candidates={feed.candidates}
              statuses={feed.statuses}
              defaultProjectKey={feed.defaultProjectKey}
              directory={directory}
              onClose={() => setSlots((open) => closeSlot(open, slot))}
              scopeKeys={scope.keys}
              onCreated={onCreated}
            />
          ))}
        </ModalRow>
      </IssueInViewContext.Provider>
    </ConsoleContext.Provider>
  );
}
