import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import type { ReactNode } from 'react';
import { useLocation, useNavigate } from 'react-router-dom';
import { Button } from '@hatch/ui';
import { appHref } from '../lib/basename';
import { assistantNoticeState, pickRunner } from '../lib/assistantState';
import { readAssistantPanel, writeAssistantPanel } from '../lib/assistantPanel';
import { conversationTitle, turnsOf } from '../lib/conversationLines';
import { NEW, useAssistantComposer } from '../lib/useAssistantComposer';
import { AssistantPanelContext, useAssistantPanel } from '../lib/useAssistantPanel';
import type { AssistantPanel as AssistantPanelValue } from '../lib/useAssistantPanel';
import { useConversation } from '../lib/useConversation';
import { useConversationList } from '../lib/useConversationList';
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
    setState((prev) => ({ ...prev, conversationId: id }));
  }, []);

  const draftKey = state.conversationId ?? NEW;
  const setDraft = useCallback(
    (text: string) => setState((prev) => ({ ...prev, drafts: { ...prev.drafts, [prev.conversationId ?? NEW]: text } })),
    [],
  );

  const toggle = useCallback(() => setState((prev) => ({ ...prev, open: !prev.open })), []);
  // Escape, and the panel's own Close button, give the bar's entry its focus
  // back - the one place that needs the ref `registerEntry` held.
  const close = useCallback(() => {
    setState((prev) => (prev.open ? { ...prev, open: false } : prev));
    entry.current?.focus();
  }, []);

  const value = useMemo<AssistantPanelValue>(
    () => ({
      open: state.open,
      conversationId: state.conversationId,
      setConversationId,
      draft: state.drafts[draftKey] ?? '',
      setDraft,
      toggle,
      close,
      registerEntry,
    }),
    [state, draftKey, setConversationId, setDraft, toggle, close, registerEntry],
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

  const openId = panel.conversationId ?? undefined;
  const thread = useConversation(openId);
  const shown = wide && panel.open && !underAssistantPage(pathname);

  const conversation = openId !== undefined ? thread.conversation : null;
  const running = conversation !== null && conversation.state !== 'idle';
  const events = conversation?.events ?? [];
  const lastEvent = events.at(-1)?.id ?? 0;
  const turns = conversation ? turnsOf(events, conversation.state) : [];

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
     prior key is nothing a real key equals - the composer catches up to
     what storage remembers rather than the other way round, so a reload
     brings the typed text back instead of the composer's empty start
     overwriting it. */
  const seededKey = useRef<string | null>(null);
  useEffect(() => {
    if (seededKey.current !== key) {
      seededKey.current = key;
      if (composer.draft !== panel.draft) composer.setDraft(panel.draft);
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

  const context: ThreadContext = {
    state: conversation?.state ?? 'queued',
    runner: conversation?.runner ?? runner?.name ?? '',
    runnerState: conversation?.runnerState ?? runner?.state ?? 'off',
    cutNoticed: noticed.cutNoticed,
    now,
    projectKeys: projects.map((p) => p.key),
    issueHref: (issue) => appHref(`/issues/${issue}`),
    onIssue: (issue) => navigate(`/issues/${issue}`),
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
            <p className="text-muted">Ask about the board or the code. The answer is written here.</p>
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
