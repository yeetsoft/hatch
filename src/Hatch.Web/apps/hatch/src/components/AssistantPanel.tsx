import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { appHref } from '../lib/basename';
import { assistantNoticeState, pickRunner } from '../lib/assistantState';
import { readAssistantPanel, seedDraft, writeAssistantPanel } from '../lib/assistantPanel';
import { conversationTitle, turnsOf } from '../lib/conversationLines';
import { BOARD, HOME } from '../lib/nav';
import { NEW, useAssistantComposer } from '../lib/useAssistantComposer';
import { AssistantPanelContext, useAssistantPanel } from '../lib/useAssistantPanel';
import type { AssistantPanel as AssistantPanelValue } from '../lib/useAssistantPanel';
import { useIssueInView } from '../lib/useConsole';
import { useConversation } from '../lib/useConversation';
import { useConversationList } from '../lib/useConversationList';
import { useMarkConversationSeen } from '../lib/useMarkConversationSeen';
import { useProjects } from '../lib/useProjects';
import { useWidePanel } from '../lib/viewport';
import { NoRunner } from '../pages/AssistantPage';
import { AssistantComposer } from './AssistantComposer';
import { AssistantNotice } from './AssistantNotice';
import { RunnerChip, RunnerPicker, TurnView, type ThreadContext } from './AssistantThread';

/** Whether a dialog is already open - restated from
    components/ConsoleProvider.tsx's own `dialogOpen`, which is not exported:
    Escape under a dialog closes the dialog, never the panel under it. */
function dialogOpen(): boolean {
  return document.querySelector('[aria-modal="true"]') !== null;
}

/**
 * The docked Assistant panel's state: whether it is open, which conversation
 * it shows, and what is typed into its box - all of it kept in
 * `localStorage` (lib/assistantPanel.ts), so a reload or a change of page
 * brings it back.
 *
 * Plain React state seeded once from storage and written back on every
 * change: mounted once, above `<Routes>` (App.tsx), so only a hard reload
 * ever needs the stored copy read back.
 *
 * The context and the hook that reads it are in lib/useAssistantPanel.ts -
 * see the note there on why they are not here.
 */
export function AssistantPanelProvider({ children }: { children: ReactNode }) {
  const [state, setState] = useState(() => readAssistantPanel());
  useEffect(() => writeAssistantPanel(state), [state]);

  const entry = useRef<HTMLElement | null>(null);
  const registerEntry = useCallback((el: HTMLElement | null) => {
    entry.current = el;
  }, []);

  const setConversationId = useCallback((id: string | null) => {
    setState((prev) => ({ ...prev, conversationId: id, subjectKey: null }));
  }, []);
  const openFor = useCallback((subjectKey: string | null) => {
    setState((prev) => ({ ...prev, open: true, conversationId: null, subjectKey }));
  }, []);

  const draftKey = state.conversationId ?? NEW;
  const setDraft = useCallback(
    (text: string) => setState((prev) => ({ ...prev, drafts: { ...prev.drafts, [prev.conversationId ?? NEW]: text } })),
    [],
  );

  // A subject belongs to the opening it was given for: closing the panel, or
  // opening it by the bar's button, offers whatever is in view then instead.
  const toggle = useCallback(() => setState((prev) => ({ ...prev, open: !prev.open, subjectKey: null })), []);
  // Escape, and the panel's own Close button, give the bar's entry its focus
  // back - the one place that needs the ref `registerEntry` held.
  const close = useCallback(() => {
    setState((prev) => (prev.open ? { ...prev, open: false, subjectKey: null } : prev));
    entry.current?.focus();
  }, []);

  const value = useMemo<AssistantPanelValue>(
    () => ({
      open: state.open,
      conversationId: state.conversationId,
      setConversationId,
      subjectKey: state.subjectKey,
      openFor,
      draft: state.drafts[draftKey] ?? '',
      setDraft,
      toggle,
      close,
      registerEntry,
    }),
    [state, draftKey, setConversationId, openFor, setDraft, toggle, close, registerEntry],
  );

  return <AssistantPanelContext.Provider value={value}>{children}</AssistantPanelContext.Provider>;
}

/** Whether `pathname` is `/assistant` or a conversation under it, where the
    entry opens no panel and draws the page instead. */
function underAssistantPage(pathname: string): boolean {
  return pathname === '/assistant' || pathname.startsWith('/assistant/');
}

/**
 * The docked aside beside `<main>`, on a window wide enough to hold it
 * (`useWidePanel`) and off `/assistant` itself, which already draws the same
 * conversation full width.
 *
 * Mounted once, beside the provider rather than inside it: it sits in the
 * flex row next to `<main>` (App.tsx), not inside whatever the provider
 * returns.
 */
export function AssistantPanel() {
  const panel = useAssistantPanel();
  const wide = useWidePanel();
  const { pathname } = useLocation();
  const navigate = useNavigate();
  const { projects } = useProjects();
  const list = useConversationList();
  const issueInView = useIssueInView();

  const openId = panel.conversationId ?? undefined;
  const thread = useConversation(openId);
  const shown = wide && panel.open && !underAssistantPage(pathname);

  const conversation = openId !== undefined ? thread.conversation : null;
  const running = conversation !== null && conversation.state !== 'idle';
  const events = conversation?.events ?? [];
  const lastEvent = events.at(-1)?.id ?? 0;
  const turns = conversation ? turnsOf(events, conversation.state, thread.receipts) : [];

  const [picked, setPicked] = useState<string | null>(null);
  const runners = list.runners;
  const now = new Date();
  const runner = pickRunner(runners, picked, now);
  const noRunner = runners !== null && runners.length === 0;
  const noticed = assistantNoticeState({ conversation, runner, runners, turns }, now);

  const key = openId ?? NEW;
  const composer = useAssistantComposer({
    key,
    openId,
    runner,
    lastEvent,
    restart: thread.restart,
    reload: list.reload,
    onStarted: panel.setConversationId,
  });

  /* The composer's own draft is in-memory only; the panel's is the one kept
     in storage. On a key switch - including the first render, where the
     prior key is nothing a real key equals - each is brought to what
     `seedDraft` picks: storage's text on a reload, so the composer's empty
     start does not overwrite it, and the composer's where it holds some, so a
     first message refused and put back under its new conversation is kept. */
  const seededKey = useRef<string | null>(null);
  useEffect(() => {
    if (seededKey.current !== key) {
      seededKey.current = key;
      const next = seedDraft(composer.draft, panel.draft);
      if (next !== composer.draft) composer.setDraft(next);
      if (next !== panel.draft) panel.setDraft(next);
      return;
    }
    if (composer.draft !== panel.draft) panel.setDraft(composer.draft);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, composer.draft]);

  useEffect(() => {
    if (!shown) return;
    const onKeyDown = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || e.defaultPrevented) return;
      if (dialogOpen()) return;
      e.preventDefault();
      panel.close();
    };
    document.addEventListener('keydown', onKeyDown);
    return () => document.removeEventListener('keydown', onKeyDown);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [shown]);

  /* A closed panel still follows its conversation, so it marks only while shown. */
  const ended = turns.filter((turn) => turn.end !== 'open').length;
  useMarkConversationSeen(conversation, ended, shown);

  if (!shown) return null;

  const picker =
    openId === undefined && runner ? <RunnerPicker runners={runners!} picked={runner} onPick={setPicked} /> : null;
  const chip =
    openId === undefined
      ? picker
      : conversation?.runner && (
          <RunnerChip name={conversation.runner} state={conversation.runnerState} facts={noticed.facts} />
        );

  /* "Carry on with" starts over on another runner, with what was last asked in the box, unsent. */
  const carryOn = (name: string) => {
    const text = noticed.retryTurn?.text ?? turns.at(-1)?.text ?? '';
    setPicked(name);
    panel.setConversationId(null);
    if (text !== '') panel.setDraft(text);
  };
  /* What a new conversation offers to ask about: the issue the console opened
     the panel for, else the one in view as this renders. Nothing in view, no
     chip. The two standing questions are the board's. */
  const subject = openId === undefined ? (panel.subjectKey ?? issueInView()) : null;
  const onBoard = pathname === BOARD || pathname === HOME;
  const suggestions =
    subject === null
      ? []
      : [`Ask about ${subject}`, ...(onBoard ? ['What is waiting on me?', 'Why is nothing moving?'] : [])];
  const canAsk = runner !== null && runner.state !== 'off' && !composer.sending;

  const context: ThreadContext = {
    state: conversation?.state ?? 'queued',
    runner: conversation?.runner ?? runner?.name ?? '',
    runnerState: conversation?.runnerState ?? runner?.state ?? 'off',
    cutNoticed: noticed.cutNoticed,
    now,
    projectKeys: projects.map((p) => p.key),
    issueHref: (issue) => appHref(`/issues/${issue}`),
    onIssue: (issue) => navigate(`/issues/${issue}`),
    onPath: (path) => navigate(path),
  };

  const openAsPage = () => {
    navigate(openId !== undefined ? `/assistant/${openId}` : '/assistant');
    panel.close();
  };

  return (
    <aside className="hatch-assistant-panel" aria-label={`Assistant${conversation ? `: ${conversationTitle(conversation.title)}` : ''}`}>
      <header className="hatch-assistant-head">
        {chip}
        <Button aria-label="New conversation" title="New conversation" onClick={() => panel.setConversationId(null)}>
          +
        </Button>
        <Button onClick={openAsPage}>Open as a page</Button>
        <Button onClick={panel.close}>Close</Button>
      </header>
      <div className="hatch-assistant-log" role="log" aria-live="polite">
        {turns.map((turn) => (
          <TurnView key={turn.turnId} turn={turn} context={context} />
        ))}
        {composer.unsent !== null && <div className="hatch-assistant-me">{composer.unsent}</div>}
        {turns.length === 0 && composer.unsent === null && noticed.notice?.kind !== 'none' && (
          openId !== undefined && conversation === null ? (
            <p className="text-muted">Loading…</p>
          ) : openId === undefined && noRunner ? (
            <NoRunner />
          ) : (
            <>
              {suggestions.length > 0 && (
                <div className="hatch-assistant-suggestions">
                  {suggestions.map((text) => (
                    <Button key={text} disabled={!canAsk} onClick={() => void composer.send(text)}>
                      {text}
                    </Button>
                  ))}
                </div>
              )}
              <p className="text-muted">Ask about the board or the code. The answer is written here.</p>
            </>
          )
        )}
        <AssistantNotice
          notice={noticed.notice}
          runners={runners}
          facts={noticed.facts}
          now={now}
          retry={
            conversation && noticed.retryTurn
              ? { conversationId: conversation.id, text: noticed.retryTurn.text, restart: thread.restart }
              : null
          }
          onMove={carryOn}
        />
      </div>
      {!(openId === undefined && noRunner) && (
        <AssistantComposer
          value={composer.draft}
          placeholder={
            noticed.lock.placeholder ??
            (openId === undefined
              ? `Ask ${runner?.name ?? 'your runner'} something new…`
              : `Message ${conversation?.runner || 'the runner'}…`)
          }
          hint={
            openId === undefined
              ? runner
                ? `Starts a new conversation on ${runner.name}.`
                : ''
              : 'Reads only, beside the loop.'
          }
          running={running}
          stopping={conversation?.stopRequested ?? false}
          sending={composer.sending}
          disabled={openId === undefined ? runner === null || runner.state === 'off' : conversation === null}
          locked={noticed.lock.locked}
          noStop={noticed.lock.noStop}
          error={composer.error}
          onChange={composer.setDraft}
          onSend={() => void composer.send()}
          onStop={() => void composer.stop()}
        />
      )}
    </aside>
  );
}
