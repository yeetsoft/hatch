/* The console: `/` on any page opens a prompt and a list, and taking a row
   goes to that issue, or runs that command.

   The prompt's first character picks what it lists: nothing or `/` is issues,
   `>` is commands, `?` says what the prompt understands. This is the shell:
   the prompt, the list, the keys and the look. What a row is, and what typing
   finds, come from lib/goTo.ts (issues), lib/consoleCommands.ts (commands) and
   lib/consolePrompt.ts (the prefixes), which is where they are tested. What is
   here is state and events.

   Not a <Modal>. Modal is a titled card with a close button and a body 720px
   wide; this is one prompt and a list, and its keyboard is IssuePicker's - the
   input keeps focus while the list is driven, and a click on a row must not
   take it away. It takes on Modal's two duties all the same: it marks itself
   `role="dialog"` and `aria-modal="true"`, which is what the Undo shortcut and
   the confirmation clock both look for, and it gives focus back on dismissal.

   Status, Priority and Pre-approval are the commands that do not close it. Each
   swaps the list for its own: `>status` for the issue's columns, `>priority` and
   `>pre-approval` for the levels. A column moves the issue through the page's
   own `send`; if that closes work, what is under the issue is asked as two rows,
   Yes and No, where the status bar would have opened a dialog. A level sends
   what the band sends, and the page reloads. A refusal is said in the status
   line and the console stays.

   Mounted only while open, so the prompt starts empty every time - the rule
   IssuePicker states for the same reason. */

import {
  useEffect,
  useLayoutEffect,
  useId,
  useMemo,
  useRef,
  useState,
  type KeyboardEvent,
  type ReactNode,
} from 'react';
import { StatusDot } from './StatusPill';
import { boardColumns } from '../lib/columns';
import {
  SEARCH_ROW,
  entryKeys,
  goToStatus,
  issueTabPath,
  pastedKeyTarget,
  searchTabPath,
  whereOnBoard,
} from '../lib/goTo';
import type { Mark } from '../lib/goTo';
import { listEntries, mergeAnswer, scopeToken } from '../lib/goToKeys';
import type { GoToListing } from '../lib/goToKeys';
import { useGoTo } from '../lib/useGoTo';
import {
  commandList,
  commandRows,
  commandStatus,
  preApprovalStepRows,
  priorityStepRows,
  statusStepRows,
} from '../lib/consoleCommands';
import type { Command, CommandContext, CommandEnv, CommandStep } from '../lib/consoleCommands';
import { MODE_LABEL, MODE_VERB, PREFIXES, keyRows, parsePrompt } from '../lib/consolePrompt';
import { closeQuestion, questionRows } from '../lib/consoleQuestion';
import { message } from '../lib/errors';
import { PRE_APPROVAL_OWN_LEVELS } from '../lib/preApproval';
import type { PreApprovalOwn } from '../lib/preApproval';
import { PRIORITY_OWN_LEVELS } from '../lib/priority';
import type { PriorityOwn } from '../lib/priority';
import { confirmMove } from '../lib/protectedColumns';
import { searchPath } from '../lib/search';
import { appHref } from '../lib/basename';
import {
  currentPlatform,
  isMacCaretChord,
  isNewTabShortcut,
  isPrintShortcut,
  postShortcutLabel,
  printShortcutLabel,
} from '../lib/shortcuts';
import { useStandalone } from '../lib/viewport';
import type { CloseSubtree } from '../lib/useCloseSubtree';
import type { IssueCard, Project, Status } from '../types';

export interface OmniBarProps {
  /** What the prompt starts with, caret at the end: `?` opens on help, empty on
      the issue list. Read once, since the console is mounted only while open. */
  initialQuery: string;
  /** The console was opened by the print chord, so its footer says the chord
      prints. Read once, like `initialQuery`. */
  openedByPrint: boolean;
  /** Every issue the board holds, filtered or not - the console narrows them to
      the scope itself. */
  cards: IssueCard[];
  statuses: Status[];
  /** The keys the board's filter lets through, for saying which rows are hidden;
      null off the board, where nothing is. */
  visibleKeys: Set<string> | null;
  /** The tab's scope: `[]` is every project. */
  scopeKeys: string[];
  /** The scope's projects, whose issue numbers say which keys exist; every
      project when unscoped. */
  projects: Project[];
  /** Every project, scoped or not: a whole key outside the scope is still listed. */
  allProjects: Project[];
  /** The scope as project ids, for the one request the console makes. */
  scopeIds: number[];
  /** A row was taken. The console does not give focus back: whoever took it is
      about to put it somewhere. */
  onTake: (card: IssueCard) => void;
  /** A row was taken that the page holds no card for yet: its key alone. The page
      has nothing to ring, so this opens the issue. Otherwise as `onTake`. */
  onTakeKey: (key: string) => void;
  /** The trailing row was taken; the console does not give focus back, for the
      reason `onTake` does not. */
  onSearch: (path: string) => void;
  /** Where the person is and who they are, for which commands are offered. */
  commandContext: CommandContext;
  /** What a command that closes the console runs against. */
  env: Pick<
    CommandEnv,
    'go' | 'setTheme' | 'changeFilter' | 'newIssue' | 'openQueue' | 'openTrains' | 'print' | 'askAssistant'
  >;
  /** The question after a move that closes work: its state, and what answering
      does. It lives above the console, so the move's own page can hand it an
      offer. */
  closing: CloseSubtree;
  /** Moves the issue in view. Rejects with the server's refusal. */
  onMove: (key: string, statusId: number) => Promise<MoveOutcome>;
  /** Sets the issue in view's priority or pre-approval, then has the page
      reload. Rejects with the server's refusal. */
  onSet: (key: string, change: SetChange) => Promise<void>;
  /** The console is done. Focus has already gone back to where it was where the
      person is still on this page - a command that runs, or a dismissal. */
  onClose: () => void;
}

/** How a move came out, from the console's side: nothing to ask, a question to
    ask inline, or a dialog that took over. */
export type MoveOutcome = 'moved' | 'offered' | 'asked';

/** What the prompt says it is doing in a step, and its verb. */
const STEP_LABEL: Record<CommandStep, string> = {
  status: 'Set the status',
  priority: 'Set the priority',
  preapproval: 'Set the pre-approval',
};
const STEP_VERB: Record<CommandStep, string> = { status: 'status', priority: 'priority', preapproval: 'pre-approval' };

/** A level the console sets: what the band's own press sends. */
export type SetChange = { kind: 'priority'; level: PriorityOwn } | { kind: 'preapproval'; level: PreApprovalOwn };

/** The text with its matched runs lit. */
function Marked({ text, marks }: { text: string; marks: Mark[] }): ReactNode {
  const parts: ReactNode[] = [];
  let at = 0;
  for (const mark of marks) {
    if (mark.start > at) parts.push(text.slice(at, mark.start));
    parts.push(<mark key={mark.start}>{text.slice(mark.start, mark.end)}</mark>);
    at = mark.end;
  }
  if (at < text.length) parts.push(text.slice(at));
  return parts;
}

export function OmniBar({
  initialQuery,
  openedByPrint,
  cards,
  statuses,
  visibleKeys,
  scopeKeys,
  projects,
  allProjects,
  scopeIds,
  onTake,
  onTakeKey,
  onSearch,
  commandContext,
  env,
  closing,
  onMove,
  onSet,
  onClose,
}: OmniBarProps) {
  const [query, setQuery] = useState(initialQuery);
  /* The second list a command opened, or null. In one, the prompt's text only
     narrows that list: there is no prefix to read. */
  const [step, setStep] = useState<CommandStep | null>(null);
  /* A move or a set is on its way: what it is, as the status line's sentence.
     The ref is what the blur and the keys read, since they may fire before a
     render has seen the state. */
  const [moving, setMoving] = useState<string | null>(null);
  const movingNow = useRef(false);
  /* The server's refusal, in its own words, until the person does anything else. */
  const [failure, setFailure] = useState<string | null>(null);
  /* A key, not an index, and null for "the first row". Derived at render below
     rather than kept in step by an effect, so the board's refresh - which hands
     this fresh cards - cannot move it to a different issue. */
  const [highlight, setHighlight] = useState<string | null>(null);

  const input = useRef<HTMLInputElement>(null);
  const activeRow = useRef<HTMLLIElement>(null);
  const opener = useRef<Element | null>(document.activeElement);
  /* Set once a row is taken, so that unmounting a focused panel - which some
     browsers answer with a focusout - does not run the dismissal and pull focus
     back from the card. Also what makes a dismissal happen only once, when a
     scrim press and the blur it causes arrive together. */
  const done = useRef(false);

  const standalone = useStandalone();

  const base = useId();
  const listId = `${base}-list`;
  const rowId = (key: string) => `${base}-row-${key}`;
  const searchRowId = `${base}-row-search`;

  const parsed = parsePrompt(query);
  const mode = step ? 'commands' : parsed.mode;
  const asked = step ? query : parsed.query;
  const { isAdmin, pathname, view, canSet, filters } = commandContext;
  const offer = closing.offer;

  /* Listed from the projects' numbers at once, and titled from the cards in
     hand; the server's one answer is laid over them when it lands. */
  const listing = useMemo<GoToListing>(
    () =>
      mode === 'issues'
        ? listEntries({ cards, projects, allProjects, scopeKeys, query: asked })
        : { entries: [], total: 0, unheld: 0 },
    [mode, cards, projects, allProjects, scopeKeys, asked],
  );
  const { answer, pending } = useGoTo(asked, mode === 'issues', scopeIds, (q) =>
    listEntries({ cards, projects, allProjects, scopeKeys, query: q }),
  );
  const scope = scopeToken(scopeIds);
  const { entries, total } = useMemo(
    () => mergeAnswer(listing, answer, asked, scope),
    [listing, answer, asked, scope],
  );
  const more = answer !== null && answer.more && answer.scope === scope && answer.query === asked.trim();
  const commands = useMemo(
    () => commandList({ isAdmin, pathname, view, canSet, filters }),
    [isAdmin, pathname, view, canSet, filters],
  );
  const stepCommands = useMemo(() => {
    if (!step || !view) return [];
    return step === 'status' ? statusStepRows(view) : step === 'priority' ? priorityStepRows(view) : preApprovalStepRows(view);
  }, [step, view]);
  const found = useMemo(
    () =>
      step
        ? commandRows(stepCommands, asked, Infinity)
        : mode === 'commands'
          ? commandRows(commands, asked)
          : { rows: [] as Command[], total: 0 },
    [step, stepCommands, mode, commands, asked],
  );
  const answers = useMemo(() => questionRows(), []);
  const columns = useMemo(() => boardColumns(statuses), [statuses]);
  /* One order for every mode, so `move` and `take` stay one code path: help
     has no rows to take, and so no order. */
  const order = offer
    ? answers.map((answer) => answer.id)
    : mode === 'issues'
      ? entryKeys(entries, asked)
      : mode === 'commands'
        ? found.rows.map((command) => command.id)
        : [];
  const active = highlight !== null && order.includes(highlight) ? highlight : (order[0] ?? null);
  const activeIndex = order.indexOf(active ?? '');
  const activeCommand = found.rows.find((command) => command.id === active);

  function dismiss() {
    if (done.current) return;
    done.current = true;
    if (opener.current instanceof HTMLElement) opener.current.focus();
    onClose();
  }

  /* The question is over once its offer goes - answered either way, or closed. */
  const asking = useRef(false);
  const dismissNow = useRef(dismiss);
  useEffect(() => {
    dismissNow.current = dismiss;
  });
  useEffect(() => {
    if (offer) asking.current = true;
    else if (asking.current) {
      asking.current = false;
      dismissNow.current();
    }
  }, [offer]);

  async function startMove(statusId: number) {
    const target = view?.statuses.find((status) => status.id === statusId);
    if (!view || !target || movingNow.current || done.current) return;
    const { key } = view.card;

    // A contribution going where its merge happens is asked about in a dialog
    // over the page, and the move is known to need it already: the console goes
    // first, so the dialog's opener is where the person was.
    if (confirmMove(target, view.card)) {
      done.current = true;
      if (opener.current instanceof HTMLElement) opener.current.focus();
      onClose();
      onMove(key, statusId).catch(() => {});
      return;
    }

    movingNow.current = true;
    setMoving(`moving ${key} to ${target.name}…`);
    setFailure(null);
    try {
      const outcome = await onMove(key, statusId);
      if (done.current) {
        // Dismissed while it was on its way: an offer made since has nobody to ask.
        if (outcome === 'offered') closing.close();
      } else if (outcome === 'asked') {
        // A dialog took focus, and is about to be where the person is: do not
        // pull it back to where they were.
        done.current = true;
        onClose();
      } else if (outcome === 'moved') dismiss();
    } catch (err) {
      if (!done.current) setFailure(message(err));
    } finally {
      movingNow.current = false;
      setMoving(null);
    }
  }

  async function startSet(change: SetChange) {
    if (!view || movingNow.current || done.current) return;
    const { key } = view.card;
    const word = change.kind === 'priority' ? 'priority' : 'pre-approval';
    const level = (change.kind === 'priority' ? PRIORITY_OWN_LEVELS : PRE_APPROVAL_OWN_LEVELS).find(
      (l) => l.name === change.level,
    )?.word;

    movingNow.current = true;
    setMoving(`setting ${key} ${word} to ${level}…`);
    setFailure(null);
    try {
      await onSet(key, change);
      if (!done.current) dismiss();
    } catch (err) {
      if (!done.current) setFailure(message(err));
    } finally {
      movingNow.current = false;
      setMoving(null);
    }
  }

  function openStep(next: CommandStep) {
    setStep(next);
    setQuery('');
    setHighlight(null);
    setFailure(null);
  }

  function leaveStep() {
    setStep(null);
    setQuery('>');
    setHighlight(null);
    setFailure(null);
  }

  const commandEnv: CommandEnv = {
    ...env,
    move: (statusId) => void startMove(statusId),
    setPriority: (level) => void startSet({ kind: 'priority', level }),
    setPreApproval: (level) => void startSet({ kind: 'preapproval', level }),
    openStep,
  };

  function take(index: number) {
    if (done.current || movingNow.current || index < 0 || index >= order.length) return;
    if (offer) {
      if (closing.busy) return;
      if (order[index] === 'yes') closing.confirm();
      else closing.close();
      return;
    }
    if (mode === 'commands') {
      const command = found.rows[index];
      // Listed so the person can see it is there, and why it cannot be taken.
      if (command.disabled) return;
      if (command.stays) {
        command.run(commandEnv);
        return;
      }
      done.current = true;
      if (opener.current instanceof HTMLElement) opener.current.focus();
      onClose();
      command.run(commandEnv);
      return;
    }
    done.current = true;
    if (order[index] === SEARCH_ROW) onSearch(searchPath(asked)!);
    else {
      const { card, key } = entries[index];
      if (card) onTake(card);
      else onTakeKey(key);
    }
  }

  function move(to: number) {
    const key = order[Math.min(Math.max(to, 0), order.length - 1)];
    if (key !== undefined) {
      setHighlight(key);
      setFailure(null);
    }
  }

  /* Enter with a modifier on a listed issue, or on the Search row: the page in a
     tab of its own, in this tab's scope, and the console closed with nothing
     taken - no card is peeked and this tab goes nowhere. Called in the key
     handler itself, so the popup blocker sees the person's keystroke. Returns
     whether it handled the key; false leaves it to plain Enter, as in the
     installed app, the command list and the question after a move. */
  function openInNewTab(): boolean {
    if (standalone || mode !== 'issues' || offer || step || done.current || movingNow.current) return false;

    const pasted = pastedKeyTarget(asked, highlight !== null, cards);
    let path: string | null = null;
    if (pasted) path = issueTabPath('card' in pasted ? pasted.card.key : pasted.key, scopeKeys);
    else if (order[activeIndex] === SEARCH_ROW) path = searchTabPath(asked, scopeKeys);
    else if (entries[activeIndex]) path = issueTabPath(entries[activeIndex].key, scopeKeys);

    if (path === null) return true;
    window.open(appHref(path), '_blank', 'noopener,noreferrer');
    dismiss();
    return true;
  }

  function onKeyDown(e: KeyboardEvent<HTMLInputElement>) {
    if (isPrintShortcut(e.nativeEvent) && !isMacCaretChord(e.nativeEvent, currentPlatform())) {
      /* The chord that opened the console, pressed again: the browser's own print
         dialog is replaced by the page's, which opens once the console is off it. */
      e.preventDefault();
      if (done.current) return;
      dismiss();
      env.print();
    } else if (e.key === 'ArrowDown') {
      e.preventDefault(); // so the caret does not jump to the end of the prompt
      move(activeIndex + 1);
    } else if (e.key === 'ArrowUp') {
      e.preventDefault();
      move(activeIndex - 1);
    } else if (e.key === 'Enter') {
      e.preventDefault();
      if (isNewTabShortcut(e) && openInNewTab()) return;
      /* A whole key that was pasted or typed goes straight to its issue, whatever
         row the list has highlighted by now - unless the person moved the
         highlight, which says which row they want. */
      const pasted =
        mode === 'issues' && !offer && !done.current && !movingNow.current
          ? pastedKeyTarget(asked, highlight !== null, cards)
          : null;
      if (pasted) {
        done.current = true;
        if ('card' in pasted) onTake(pasted.card);
        else onTakeKey(pasted.key);
        return;
      }
      take(activeIndex);
    } else if (e.key === 'Escape') {
      e.preventDefault();
      e.stopPropagation();
      // One step back each: out of the question, out of a list, out of the console.
      if (offer) {
        if (!closing.busy) closing.close();
      } else if (step) leaveStep();
      else dismiss();
    }
  }

  // Focus can land on a prompt that starts with text with the caret at the start:
  // put it at the end, so Backspace takes the `?` the console opened on.
  useLayoutEffect(() => {
    const el = input.current;
    if (el) el.setSelectionRange(el.value.length, el.value.length);
  }, []);

  // `nearest` so the list does not jump when the row is already on screen.
  useLayoutEffect(() => {
    activeRow.current?.scrollIntoView({ block: 'nearest' });
  }, [active, query]);

  const dialogLabel = offer ? closeQuestion(offer) : step ? STEP_LABEL[step] : MODE_LABEL[mode];
  const verb = offer ? 'ask' : step ? STEP_VERB[step] : MODE_VERB[mode];
  const statusLine =
    moving ??
    failure ??
    (offer
      ? closing.busy
        ? 'closing…'
        : (closing.error ?? 'enter answers')
      : mode === 'commands'
        ? (activeCommand?.disabled ?? commandStatus(found.rows.length, found.total))
        : mode === 'help'
          ? PREFIXES.map((row) => `${row.prefix} ${row.mode === 'help' ? 'this list' : row.mode}`).join(' · ')
          : goToStatus(asked, entries.length, total, { more, pending }));
  const rowKey = (key: string) => (key === SEARCH_ROW ? searchRowId : rowId(key));

  return (
    <div
      className="hatch-omni-scrim"
      // A press on the scrim itself and not on the panel. Not a click: the
      // blur it causes would have dismissed already.
      onMouseDown={(e) => {
        if (e.target === e.currentTarget) dismiss();
      }}
    >
      <div
        className="hatch-omni"
        role="dialog"
        aria-modal="true"
        aria-label={dialogLabel}
        /* React's onBlur is focusout, so it bubbles: focus leaving for anywhere
           outside the panel closes it - except while a move is on its way, when
           a dialog it raises takes focus and the move itself says what happens
           to the console. */
        onBlur={(e) => {
          if (movingNow.current) return;
          if (!e.currentTarget.contains(e.relatedTarget)) dismiss();
        }}
        /* A press on anything but the prompt must not take focus off it - a
           blur is a dismissal. The rows say the same for themselves. */
        onMouseDown={(e) => {
          if (e.target !== input.current) e.preventDefault();
        }}
      >
        <div className="hatch-omni-prompt">
          <span className="hatch-omni-verb">{verb}</span>
          <span className="hatch-omni-chevron" aria-hidden="true">
            ❯
          </span>
          {/* type="text", not type="search": Escape inside a search input clears
              it in WebKit and Blink before the keydown reaches us. */}
          <input
            ref={input}
            type="text"
            className="hatch-omni-input"
            autoFocus
            autoComplete="off"
            autoCapitalize="off"
            spellCheck={false}
            value={query}
            aria-label={dialogLabel}
            readOnly={offer !== null}
            role="combobox"
            aria-expanded="true"
            aria-controls={listId}
            aria-autocomplete="list"
            aria-activedescendant={active === null ? undefined : rowKey(active)}
            onChange={(e) => {
              setQuery(e.target.value);
              setHighlight(null);
              setFailure(null);
            }}
            onKeyDown={onKeyDown}
          />
        </div>

        <ul
          className="hatch-omni-list"
          id={listId}
          role={mode === 'help' && !offer ? 'list' : 'listbox'}
          aria-label={offer ? 'Answers' : mode === 'help' ? 'Prefixes and keys' : mode === 'commands' ? 'Commands' : 'Issues'}
        >
          {offer && (
            <li className="hatch-omni-row hatch-omni-row--help hatch-omni-row--question" role="presentation">
              <span className="hatch-omni-marker" aria-hidden="true" />
              <span className="hatch-omni-title">
                <code>{offer.key}</code> is in {offer.column.name}. {closeQuestion(offer)}
              </span>
            </li>
          )}
          {offer &&
            answers.map((answer) => {
              const isActive = answer.id === active;
              return (
                <li
                  key={answer.id}
                  id={rowId(answer.id)}
                  role="option"
                  aria-selected={isActive}
                  ref={isActive ? activeRow : null}
                  className={`hatch-omni-row${isActive ? ' is-active' : ''}`}
                  onMouseDown={(e) => e.preventDefault()}
                  onClick={() => take(order.indexOf(answer.id))}
                  onMouseMove={() => {
                    if (!isActive) setHighlight(answer.id);
                  }}
                >
                  <span className="hatch-omni-marker" aria-hidden="true">
                    {isActive ? '❯' : ''}
                  </span>
                  <span className="hatch-omni-title">{answer.name}</span>
                </li>
              );
            })}
          {mode === 'help' &&
            !offer &&
            PREFIXES.map((row) => (
              <li key={row.prefix} className="hatch-omni-row hatch-omni-row--help">
                <span className="hatch-omni-marker" aria-hidden="true" />
                <span className="hatch-omni-prefix">{row.prefix}</span>
                <span className="hatch-omni-title">{row.line}</span>
              </li>
            ))}
          {mode === 'help' &&
            !offer &&
            keyRows(currentPlatform()).map((row) => (
              <li key={`key-${row.key}-${row.line}`} className="hatch-omni-row hatch-omni-row--help">
                <span className="hatch-omni-marker" aria-hidden="true" />
                <span className="hatch-omni-prefix">{row.key}</span>
                <span className="hatch-omni-title">{row.line}</span>
              </li>
            ))}
          {(offer ? [] : found.rows).map((command) => {
            const isActive = command.id === active;
            return (
              <li
                key={command.id}
                id={rowId(command.id)}
                role="option"
                aria-selected={isActive}
                ref={isActive ? activeRow : null}
                className={`hatch-omni-row${isActive ? ' is-active' : ''}${command.disabled ? ' is-disabled' : ''}`}
                aria-disabled={command.disabled ? true : undefined}
                title={command.disabled}
                onMouseDown={(e) => e.preventDefault()}
                onClick={() => take(order.indexOf(command.id))}
                onMouseMove={() => {
                  if (!isActive) setHighlight(command.id);
                }}
              >
                <span className="hatch-omni-marker" aria-hidden="true">
                  {isActive ? '❯' : ''}
                </span>
                <span className="hatch-omni-title">{command.name}</span>
                <span className="hatch-omni-type">{command.hint}</span>
              </li>
            );
          })}
          {(offer ? [] : entries).map((entry, index) => {
            const { card, looked } = entry;
            // The card in hand wins; else what the server said; else nothing yet.
            const shown = card ?? looked;
            const held = card ? statuses.find((s) => s.id === card.statusId) : undefined;
            const column = held
              ? { name: held.name, color: held.color }
              : looked
                ? { name: looked.statusName, color: looked.statusColor }
                : null;
            const isActive = entry.key === active;
            const filtered =
              card !== undefined && visibleKeys !== null && whereOnBoard(card, visibleKeys, columns) === 'filtered';

            return (
              <li
                key={entry.key}
                id={rowId(entry.key)}
                role="option"
                aria-selected={isActive}
                ref={isActive ? activeRow : null}
                className={`hatch-omni-row${isActive ? ' is-active' : ''}`}
                onMouseDown={(e) => e.preventDefault()}
                onClick={() => take(index)}
                /* Move, not enter: a list that scrolls under a resting pointer
                   fires enter for the row that slid beneath it. */
                onMouseMove={() => {
                  if (!isActive) setHighlight(entry.key);
                }}
              >
                <span className="hatch-omni-marker" aria-hidden="true">
                  {isActive ? '❯' : ''}
                </span>
                <span className="hatch-omni-key">
                  <Marked text={entry.key} marks={entry.field === 'key' ? entry.marks : []} />
                </span>
                <span className="hatch-omni-type">{shown?.type}</span>
                <span className="hatch-omni-title">
                  {shown ? (
                    <Marked text={shown.title} marks={entry.field === 'title' ? entry.marks : []} />
                  ) : (
                    <span className="hatch-omni-pending" aria-hidden="true">
                      …
                    </span>
                  )}
                </span>
                {column && (
                  <span className="hatch-omni-column">
                    <StatusDot status={column} />
                    {column.name}
                  </span>
                )}
                {entry.outOfScope ? (
                  <span className="hatch-omni-filtered">[out of scope]</span>
                ) : (
                  filtered && <span className="hatch-omni-filtered">[filtered]</span>
                )}
              </li>
            );
          })}
          {!offer && mode === 'issues' && searchPath(asked) !== null && (
            <li
              id={searchRowId}
              role="option"
              aria-selected={active === SEARCH_ROW}
              ref={active === SEARCH_ROW ? activeRow : null}
              className={`hatch-omni-row hatch-omni-row--search${active === SEARCH_ROW ? ' is-active' : ''}`}
              onMouseDown={(e) => e.preventDefault()}
              onClick={() => take(entries.length)}
              onMouseMove={() => {
                if (active !== SEARCH_ROW) setHighlight(SEARCH_ROW);
              }}
            >
              <span className="hatch-omni-marker" aria-hidden="true">
                {active === SEARCH_ROW ? '❯' : ''}
              </span>
              <span className="hatch-omni-title">Search everything for “{asked.trim()}”</span>
            </li>
          )}
        </ul>

        <div className="hatch-omni-status">
          <span aria-live="polite">{statusLine}</span>
          <span className="hatch-omni-keys" aria-hidden="true">
            {(mode !== 'help' || offer) && (
              <>
                <kbd>↑↓</kbd> move <kbd>↵</kbd>{' '}
                {offer ? 'answer' : step ? 'set' : mode === 'commands' ? 'run' : 'open'}{' '}
                {mode === 'issues' && !offer && !step && !standalone && (
                  <>
                    <kbd>{postShortcutLabel(currentPlatform())}</kbd> new tab{' '}
                  </>
                )}
              </>
            )}
            {openedByPrint && (
              <>
                <kbd>{printShortcutLabel(currentPlatform())}</kbd> print{' '}
              </>
            )}
            <kbd>esc</kbd>
          </span>
        </div>
      </div>
    </div>
  );
}
