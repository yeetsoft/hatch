import { Fragment, useState, type MouseEvent, type ReactNode, type RefObject } from 'react';
import { Link } from 'react-router-dom';
import { Button, Menu } from '@hatch/ui';
import { assistantChipGlyph, assistantChipLabel } from '../lib/assistantState';
import {
  ranPhrase,
  runnerGlyphLabel,
  runnerGlyphOf,
  runnerStateWord,
  workingLine,
  type TakeoverMark as Mark,
  type Turn,
} from '../lib/conversationLines';
import { linkIssueKeys } from '../lib/linkIssueKeys';
import { renderMarkdown } from '../lib/markdown';
import type { ConversationRunner, ConversationRunnerState, ConversationState } from '../types';
import { AssistantReceipt } from './AssistantReceipt';
import { TakeoverMark } from './AssistantTakeover';
import { RunnerGlyph } from './RunnerGlyph';

/** The runner a conversation is on. It is fixed, so there is no menu. */
export function RunnerChip({
  name,
  state,
  facts = null,
}: {
  name: string;
  state: ConversationRunnerState;
  /** What the runner is doing beyond idle or working: paused, out of usage, its agent down. */
  facts?: ConversationRunner | null;
}) {
  const glyph = assistantChipGlyph(facts, state);
  return (
    <span className="hatch-assistant-chip">
      <RunnerGlyph state={glyph} label={facts ? assistantChipLabel(name, glyph) : runnerGlyphLabel(name, state)} />
      <strong>{name}</strong>
    </span>
  );
}

/** The runner a new conversation will start on: a name, or a menu where there is a choice. */
export function RunnerPicker({
  runners,
  picked,
  onPick,
}: {
  runners: ConversationRunner[];
  picked: ConversationRunner;
  onPick: (name: string) => void;
}) {
  if (runners.length < 2) return <RunnerChip name={picked.name} state={picked.state} facts={picked} />;

  const glyphOf = (r: ConversationRunner) => assistantChipGlyph(r, r.state);

  return (
    <Menu
      label={`Runner: ${picked.name}`}
      align="end"
      hover={false}
      trigger={(props) => (
        <button {...props} className="hatch-assistant-chip hatch-assistant-chip--menu">
          <RunnerGlyph state={glyphOf(picked)} label={assistantChipLabel(picked.name, glyphOf(picked))} />
          <strong>{picked.name}</strong>
          <span aria-hidden="true">▾</span>
        </button>
      )}
    >
      {runners.map((runner) => (
        <Menu.Item
          key={runner.name}
          as="button"
          type="button"
          className="hatch-assistant-choice"
          aria-pressed={runner.name === picked.name}
          disabled={runner.state === 'off' && runner.live}
          onClick={() => onPick(runner.name)}
        >
          <RunnerGlyph state={glyphOf(runner)} label={assistantChipLabel(runner.name, glyphOf(runner))} />
          <strong>{runner.name}</strong>
          <span className="text-muted">
            {runnerStateWord(runner.state)}
            {runner.state === 'working' && runner.claimKey ? ` ${runner.claimKey}` : ''}
          </span>
          {runner.state === 'off' && runner.why && <span className="hatch-assistant-choice__why">{runner.why}</span>}
        </Menu.Item>
      ))}
    </Menu>
  );
}

export interface ThreadContext {
  state: ConversationState;
  runner: string;
  runnerState: ConversationRunnerState;
  /** The turn whose cut-off the notice below the log already tells, so the turn does not say it twice. */
  cutNoticed?: string | null;
  now: Date;
  /** The keys of the projects this board has, for linking issue keys. */
  projectKeys: readonly string[];
  issueHref: (key: string) => string;
  onIssue: (key: string) => void;
  /** Follows an in-app path the answer links to, as `/issues/KEY#priority`, without leaving the page. */
  onPath?: (path: string) => void;
}

/** One turn: what the person said, then what came back. */
export function TurnView({ turn, context }: { turn: Turn; context: ThreadContext }) {
  const [opened, setOpened] = useState(false);
  const { runner, runnerState, now, state } = context;
  const ran = ranPhrase(turn);
  const working = turn.end === 'open' ? workingLine(turn, state, runner, now) : null;

  const follow = (e: MouseEvent<HTMLDivElement>) => {
    if (e.button !== 0 || e.metaKey || e.ctrlKey || e.shiftKey || e.altKey) return;
    const key = (e.target as Element).closest('a[data-issue-key]')?.getAttribute('data-issue-key');
    if (key) {
      e.preventDefault();
      context.onIssue(key);
      return;
    }

    /* A link the assistant wrote to a page here, such as the control it names
       for a press that is yours. Routed, so the conversation stays put. */
    const anchor = (e.target as Element).closest('a');
    const href = anchor?.getAttribute('href');
    if (context.onPath && href && /^\/(?!\/)/.test(href) && !anchor?.hasAttribute('target')) {
      e.preventDefault();
      context.onPath(href);
    }
  };

  return (
    <>
      {turn.text !== '' && <div className="hatch-assistant-me">{turn.text}</div>}
      <div className="hatch-assistant-reply">
        <div className="hatch-assistant-who">
          <RunnerGlyph state={runnerGlyphOf(runnerState)} label={runnerGlyphLabel(runner, runnerState)} />
          <strong>{runner}</strong> · {new Date(turn.startedAt).toLocaleTimeString([], { hour: 'numeric', minute: '2-digit' })}
        </div>
        {working && (
          <div className="hatch-assistant-line">
            <span className="hatch-assistant-line__what">{working.what}</span>
            <span aria-hidden="true"> · {working.took}</span>
          </div>
        )}
        {!working && ran && (
          <button
            type="button"
            className="hatch-assistant-ran"
            aria-expanded={opened}
            onClick={() => setOpened((was) => !was)}
          >
            <span aria-hidden="true">{opened ? '▾' : '▸'} </span>
            {ran}
          </button>
        )}
        {!working && opened && (
          <ul className="hatch-assistant-activities">
            {turn.activities.map((activity) => (
              <li key={activity.id}>{activity.body}</li>
            ))}
          </ul>
        )}
        {turn.answer !== '' && (
          <div
            className="hatch-markdown hatch-assistant-answer"
            onClick={follow}
            dangerouslySetInnerHTML={{
              __html: linkIssueKeys(renderMarkdown(turn.answer), context.projectKeys, context.issueHref),
            }}
          />
        )}
        {turn.receipts.length > 0 && (
          <ul className="hatch-assistant-receipts" aria-label="What it did to the board">
            {turn.receipts.map((receipt) => (
              <AssistantReceipt key={receipt.id} receipt={receipt} />
            ))}
          </ul>
        )}
        {turn.end === 'stopped' && <p className="hatch-assistant-end">Stopped.</p>}
        {turn.end === 'failed' && turn.cut && context.cutNoticed !== turn.turnId && (
          <p className="hatch-assistant-end">The answer was cut off.</p>
        )}
        {turn.end === 'failed' && !turn.cut && <p className="hatch-assistant-end">{turn.error}</p>}
      </div>
    </>
  );
}

/** The title, pressed to rename in place where the conversation can be renamed. */
function ThreadTitle({ title, onRename }: { title: string; onRename?: (title: string) => Promise<void> }) {
  const [draft, setDraft] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (!onRename) return <h1 className="hatch-assistant-title">{title}</h1>;

  if (draft === null) {
    return (
      <h1 className="hatch-assistant-title">
        <button type="button" title="Rename" onClick={() => setDraft(title)}>
          {title}
        </button>
      </h1>
    );
  }

  const close = () => {
    setDraft(null);
    setError(null);
  };

  const save = async () => {
    const next = draft.trim();
    if (next === '' || next === title) return close();
    setBusy(true);
    try {
      await onRename(next);
      close();
    } catch (err) {
      setError(err instanceof Error ? err.message : String(err));
    } finally {
      setBusy(false);
    }
  };

  return (
    <form
      className="hatch-assistant-rename"
      onSubmit={(e) => {
        e.preventDefault();
        void save();
      }}
    >
      <input
        type="text"
        aria-label="Conversation title"
        autoFocus
        value={draft}
        onChange={(e) => setDraft(e.target.value)}
        onKeyDown={(e) => {
          if (e.key === 'Escape') close();
        }}
      />
      <Button type="submit" variant="primary" disabled={busy || draft.trim() === ''}>
        Save
      </Button>
      <Button onClick={close}>Cancel</Button>
      {error && (
        <span className="text-danger" role="alert">
          {error}
        </span>
      )}
    </form>
  );
}

/** A conversation: its head, its log and, below them, whatever it is typed into. */
export function AssistantThread({
  title,
  back = false,
  chip,
  onRename,
  onDelete,
  turns,
  marks = [],
  band,
  takeover,
  pending,
  context,
  loading = false,
  error = null,
  empty,
  notice,
  logRef,
  onScroll,
  children,
}: {
  title: string;
  /** On a phone the thread is its own screen, with a way back to the list. */
  back?: boolean;
  chip?: ReactNode;
  onRename?: (title: string) => Promise<void>;
  onDelete?: () => void;
  turns: Turn[];
  /** The machine taken and given back, each drawn where it happened. */
  marks?: readonly Mark[];
  /** Under the head, over the log: the runner is held or going back. */
  band?: ReactNode;
  /** At the foot of the log: the offer, or the wait for it. */
  takeover?: ReactNode;
  /** A message sent and not yet in the transcript. */
  pending: string | null;
  context: ThreadContext;
  loading?: boolean;
  /** What the last read failed with. */
  error?: string | null;
  /** What an empty log says. */
  empty?: ReactNode;
  /** What is wrong with the runner, drawn at the foot of the log. */
  notice?: ReactNode;
  logRef?: RefObject<HTMLDivElement | null>;
  onScroll?: () => void;
  children?: ReactNode;
}) {
  /* A mark stands before the first turn that began after it, and the rest at the end. */
  const marksBetween = (after: number, before: number) =>
    marks.filter((mark) => mark.id > after && mark.id < before).map((mark) => <TakeoverMark key={mark.id} mark={mark} />);

  return (
    <section className="hatch-assistant-thread" aria-label="Conversation">
      <header className="hatch-assistant-head">
        {back && (
          <Link to="/assistant" className="hatch-assistant-back">
            <span aria-hidden="true">‹</span>All
          </Link>
        )}
        <ThreadTitle title={title} onRename={onRename} />
        {chip}
        {onDelete && (
          <Menu
            label="Conversation actions"
            align="end"
            hover={false}
            trigger={(props) => (
              <button {...props} className="hatch-assistant-more">
                <span aria-hidden="true">⋯</span>
              </button>
            )}
          >
            <Menu.Item as="button" type="button" className="hatch-assistant-action" onClick={onDelete}>
              Delete
            </Menu.Item>
          </Menu>
        )}
      </header>
      {band}
      <div className="hatch-assistant-log" role="log" aria-live="polite" ref={logRef} onScroll={onScroll}>
        {turns.map((turn, index) => (
          <Fragment key={turn.turnId}>
            {marksBetween(turns[index - 1]?.firstId ?? 0, turn.firstId)}
            <TurnView turn={turn} context={context} />
          </Fragment>
        ))}
        {marksBetween(turns.at(-1)?.firstId ?? 0, Infinity)}
        {pending !== null && <div className="hatch-assistant-me">{pending}</div>}
        {turns.length === 0 && marks.length === 0 && pending === null && (loading ? <p className="text-muted">Loading…</p> : empty)}
        {takeover}
        {error && <p className="text-muted">{error}</p>}
        {notice}
      </div>
      {children}
    </section>
  );
}
