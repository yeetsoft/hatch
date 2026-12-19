import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { Link, useLocation, useNavigate, useParams } from 'react-router-dom';
import { Button, EmptyState, Modal } from '@hatch/ui';
import { deleteConversation, markConversationSeen, renameConversation } from '../api/client';
import { AssistantComposer } from '../components/AssistantComposer';
import { AssistantList } from '../components/AssistantList';
import { AssistantNotice } from '../components/AssistantNotice';
import { AssistantRunnerCard, WALL_OFF_NOTE, type CardRunner } from '../components/AssistantRunnerCard';
import { OfferCard, TakeoverBand, WaitingLine } from '../components/AssistantTakeover';
import { AssistantThread, RunnerChip, RunnerPicker } from '../components/AssistantThread';
import { ASK_ABOUT } from '../lib/assistantPanel';
import { announceAssistantSeen } from '../lib/assistantSeen';
import { assistantNoticeState, pickRunner } from '../lib/assistantState';
import { takeoverView } from '../lib/assistantTakeover';
import { appHref } from '../lib/basename';
import { conversationTitle, latestOffer, marksOf, touched as touchedBy, turnsOf } from '../lib/conversationLines';
import { message } from '../lib/errors';
import { NEW, useAssistantComposer } from '../lib/useAssistantComposer';
import { useConversation } from '../lib/useConversation';
import { useConversationList } from '../lib/useConversationList';
import { useMe } from '../lib/useMe';
import { usePageTitle } from '../lib/usePageTitle';
import { useProjects } from '../lib/useProjects';
import { useTakeover } from '../lib/useTakeover';
import { useUtilization } from '../lib/useUtilization';
import { usePhone } from '../lib/viewport';

/** How near the foot of the log counts as being at it, in px. */
const FOOT_SLACK = 48;

export function NoRunner() {
  return (
    <EmptyState
      message="You have no runner yet"
      action={
        <>
          <p className="text-muted">
            A conversation runs on a runner you own, on your own account, so the tokens it spends are yours.
          </p>
          <Button as={Link} to="/runner" variant="primary">
            Get the runner
          </Button>
        </>
      }
    />
  );
}

/** The question Delete waits on. Only its confirm button deletes. */
export function DeleteConversationDialog({
  title,
  open,
  busy,
  error,
  onClose,
  onConfirm,
}: {
  title: string;
  open: boolean;
  busy: boolean;
  error: string | null;
  onClose: () => void;
  onConfirm: () => void;
}) {
  return (
    <Modal open={open} onClose={onClose} title="Delete this conversation?">
      {open && (
        <div className="hatch-claim-clear">
          <p>
            This deletes “{title}” and its transcript. The tickets it touched stay, with their history.
          </p>
          {error && (
            <p className="text-danger" role="alert">
              {error}
            </p>
          )}
          <div className="hatch-form-actions">
            <Button onClick={onClose}>Leave it</Button>
            <Button variant="danger" loading={busy} onClick={onConfirm}>
              Delete
            </Button>
          </div>
        </div>
      )}
    </Modal>
  );
}

/**
 * A person talking to their own runner: the conversations, the one that is
 * open, and what it runs on. On a phone the list and the conversation are two
 * screens.
 */
export function AssistantPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const askAbout = (useLocation().state as Record<string, unknown> | null)?.[ASK_ABOUT];
  const isPhone = usePhone();
  const { me } = useMe();
  const { projects } = useProjects();
  const { reading: usage } = useUtilization();
  const { setTitle } = usePageTitle();
  const list = useConversationList();
  const thread = useConversation(id);

  const [picked, setPicked] = useState<string | null>(null);
  /* The question belongs to the conversation it was asked of: an address that changes under it closes it. */
  const [deleting, setDeleting] = useState<{ id: string; busy: boolean; error: string | null } | null>(null);
  const [now, setNow] = useState(() => new Date());
  /* Coming back to the conversation does not bring its question back. */
  useEffect(() => setDeleting(null), [id]);

  /* An address that names no conversation of the caller's draws what /assistant
     draws, and stays where it is. */
  const openId = id !== undefined && !thread.missing ? id : undefined;
  const key = openId ?? NEW;
  const conversation = openId !== undefined ? thread.conversation : null;
  const running = conversation !== null && conversation.state !== 'idle';

  const events = conversation?.events ?? [];
  const lastEvent = events.at(-1)?.id ?? 0;
  const turns = conversation ? turnsOf(events, conversation.state, thread.receipts) : [];

  const runners = list.runners;
  const runner = pickRunner(runners, picked, now);
  const noRunner = runners !== null && runners.length === 0;

  const { restart } = thread;
  const shown = assistantNoticeState({ conversation, runner, runners, turns }, now);
  const composer = useAssistantComposer({
    key,
    openId,
    runner,
    lastEvent,
    restart,
    reload: list.reload,
    onStarted: (started) => navigate(`/assistant/${started}`),
  });
  const { unsent } = composer;

  const takeover = useTakeover({ openId, offerId: latestOffer(events)?.id ?? null, restart });
  const view = takeoverView(conversation, turns, takeover, now);
  const host = conversation?.runner || 'The runner';

  /* "Carry on with" opens a new conversation on another runner and seeds the box
     with what was last asked, unsent. The box is keyed by where it is, so the
     seed waits for the address that has none. */
  const [seed, setSeed] = useState<string | null>(null);
  const carryOn = (name: string) => {
    setPicked(name);
    setSeed(shown.retryTurn?.text ?? turns.at(-1)?.text ?? '');
    if (openId !== undefined) navigate('/assistant');
  };
  useEffect(() => {
    if (seed === null || key !== NEW) return;
    if (seed !== '' && composer.draft === '') composer.setDraft(seed);
    setSeed(null);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [seed, key]);

  const threadShown = openId !== undefined || unsent !== null;

  useEffect(() => {
    setNow(new Date());
    const timer = setInterval(() => setNow(new Date()), running ? 1000 : 30_000);
    return () => clearInterval(timer);
  }, [running]);

  const loadedTitle = conversation?.title;
  useEffect(() => {
    setTitle(`Hatch - ${openId !== undefined && loadedTitle ? loadedTitle : 'Assistant'}`);
    return () => setTitle(null);
  }, [openId, loadedTitle, setTitle]);

  /* The list says the open conversation changed: something was sent from somewhere else. */
  const rowUpdatedAt = list.conversations?.find((c) => c.id === openId)?.updatedAt;
  const lastRow = useRef<{ id: string; at: string } | null>(null);
  useEffect(() => {
    if (openId === undefined || rowUpdatedAt === undefined) return;
    const before = lastRow.current;
    lastRow.current = { id: openId, at: rowUpdatedAt };
    if (before !== null && before.id === openId && before.at !== rowUpdatedAt) restart();
  }, [openId, rowUpdatedAt, restart]);

  /* Once for each turn that has ended, however many lines the next one writes. */
  const ended = turns.filter((turn) => turn.end !== 'open').length;
  const marked = useRef('');
  useEffect(() => {
    if (!conversation?.unseen || document.visibilityState !== 'visible') return;
    const mark = `${conversation.id}:${ended}`;
    if (marked.current === mark) return;
    marked.current = mark;
    markConversationSeen(conversation.id)
      .then(announceAssistantSeen)
      .catch(() => {
        marked.current = '';
      });
  }, [conversation, ended]);

  /* The log follows new text only while the reader is already at its foot. On a
     phone the document is the scroller. */
  const logRef = useRef<HTMLDivElement>(null);
  const atFoot = useRef(true);
  useLayoutEffect(() => {
    atFoot.current = true;
  }, [id]);
  useEffect(() => {
    if (!isPhone) return;
    const onScroll = () => {
      atFoot.current = window.innerHeight + window.scrollY >= document.documentElement.scrollHeight - FOOT_SLACK;
    };
    window.addEventListener('scroll', onScroll, { passive: true });
    return () => window.removeEventListener('scroll', onScroll);
  }, [isPhone]);
  /* Whatever changes what is on screen, the wall-off note and the linked keys included, which arrive late. */
  const known = `${lastEvent} ${conversation?.id} ${conversation?.state} ${me?.kind} ${projects.length} ${composer.error} ${view.kind} ${takeover.error}`;
  useLayoutEffect(() => {
    if (!threadShown || !atFoot.current) return;
    if (isPhone) window.scrollTo(0, document.documentElement.scrollHeight);
    else if (logRef.current) logRef.current.scrollTop = logRef.current.scrollHeight;
  }, [threadShown, isPhone, known, unsent]);

  /* The list is its own screen on a phone, and opens at its head. */
  useLayoutEffect(() => {
    if (isPhone && !threadShown) window.scrollTo(0, 0);
  }, [isPhone, threadShown]);

  const onLogScroll = () => {
    const el = logRef.current;
    if (el && !isPhone) atFoot.current = el.scrollHeight - el.scrollTop - el.clientHeight < FOOT_SLACK;
  };

  /* The card opens at the foot of the log, so the press follows it there. */
  const openOffer = () => {
    atFoot.current = true;
    takeover.open();
  };

  const onSend = () => {
    atFoot.current = true;
    void composer.send();
  };

  const rename = async (title: string) => {
    if (openId === undefined) return;
    await renameConversation(openId, title);
    restart();
    await list.reload();
  };

  const remove = async () => {
    if (openId === undefined) return;
    setDeleting({ id: openId, busy: true, error: null });
    try {
      await deleteConversation(openId);
      setDeleting(null);
      navigate('/assistant');
      void list.reload();
    } catch (err) {
      setDeleting({ id: openId, busy: false, error: message(err) });
    }
  };

  const wallOff = me?.kind === 'local' || me?.kind === 'none';

  const choice = runners?.find((r) => r.name === conversation?.runner);
  const cardRunner: CardRunner | null =
    openId === undefined
      ? runner && {
          name: runner.name,
          state: runner.state,
          claimKey: runner.claimKey,
          machine: runner.where,
          agent: runner.agent,
          why: runner.why,
        }
      : conversation?.runner
        ? {
            name: conversation.runner,
            state: conversation.runnerState,
            claimKey: conversation.runnerClaimKey,
            machine: conversation.machine ?? choice?.where ?? null,
            agent: conversation.agent,
            why: choice?.why ?? null,
          }
        : null;

  const picker =
    openId === undefined && runner ? <RunnerPicker runners={runners!} picked={runner} onPick={setPicked} /> : null;
  const chip =
    openId === undefined
      ? picker
      : conversation?.runner && (
          <RunnerChip name={conversation.runner} state={conversation.runnerState} facts={shown.facts} />
        );

  /* The console's Ask the Assistant, in a window too narrow for the panel,
     lands here with the issue's key: a new conversation with nothing sent yet
     offers to ask about it, as the panel's empty box does. It sits in the foot
     because the thread's empty slot is not drawn on the phone's list. */
  const asking =
    openId === undefined && unsent === null && typeof askAbout === 'string' && askAbout !== '' ? askAbout : null;
  /* The one way in on a phone, which has no runner column. */
  const takeOverHint =
    view.kind === 'held' ? (
      `${host} is yours: this conversation can change code.`
    ) : conversation && !conversation.takeover && conversation.runnerState !== 'off' ? (
      <>
        Reads only, beside the loop.{' '}
        <button type="button" className="hatch-assistant-hint__link" onClick={openOffer}>
          Take over
        </button>{' '}
        to change code.
      </>
    ) : (
      'Reads only, beside the loop.'
    );

  const composerBox =
    openId === undefined && noRunner ? null : (
      <AssistantComposer
        above={
          asking !== null && (
            <div className="hatch-assistant-suggestions">
              <Button
                disabled={runner === null || runner.state === 'off' || composer.sending}
                onClick={() => void composer.send(`Ask about ${asking}`)}
              >
                {`Ask about ${asking}`}
              </Button>
            </div>
          )
        }
        value={composer.draft}
        placeholder={
          shown.lock.placeholder ??
          (openId === undefined
            ? `Ask ${runner?.name ?? 'your runner'} something new…`
            : `Message ${conversation?.runner || 'the runner'}…`)
        }
        hint={
          openId === undefined
            ? runner
              ? `Starts a new conversation on ${runner.name}.`
              : ''
            : takeOverHint
        }
        running={running}
        stopping={conversation?.stopRequested ?? false}
        sending={composer.sending}
        disabled={openId === undefined ? runner === null || runner.state === 'off' : conversation === null}
        locked={shown.lock.locked}
        noStop={shown.lock.noStop}
        error={composer.error}
        notes={isPhone && wallOff ? [WALL_OFF_NOTE] : []}
        onChange={composer.setDraft}
        onSend={onSend}
        onStop={() => void composer.stop()}
      />
    );

  const rows = (
    <AssistantList
      conversations={list.conversations}
      currentId={openId}
      now={now}
      head={
        isPhone ? (
          picker
        ) : (
          <Button as={Link} to="/assistant">
            New
          </Button>
        )
      }
    />
  );

  const open = (
    <AssistantThread
      key={key}
      title={conversationTitle(conversation?.title)}
      back={isPhone}
      chip={chip}
      onRename={conversation ? rename : undefined}
      onDelete={conversation ? () => setDeleting({ id: conversation.id, busy: false, error: null }) : undefined}
      turns={turns}
      marks={marksOf(events)}
      band={
        (view.kind === 'held' || view.kind === 'returning') && (
          <TakeoverBand
            runner={host}
            returning={view.kind === 'returning'}
            busy={takeover.busy}
            error={takeover.error}
            onGive={() => void takeover.give()}
          />
        )
      }
      takeover={
        view.kind === 'offer' ? (
          <OfferCard
            runner={host}
            view={view}
            busy={takeover.busy}
            error={takeover.error}
            onTake={(when) => void takeover.take(when)}
            onDismiss={takeover.dismiss}
          />
        ) : (
          view.kind === 'waiting' && (
            <WaitingLine
              runner={host}
              view={view}
              busy={takeover.busy}
              error={takeover.error}
              onNow={() => void takeover.take('now')}
              onCancel={() => void takeover.give()}
            />
          )
        )
      }
      pending={unsent}
      context={{
        state: conversation?.state ?? 'queued',
        runner: conversation?.runner ?? runner?.name ?? '',
        runnerState: conversation?.runnerState ?? runner?.state ?? 'off',
        cutNoticed: shown.cutNoticed,
        now,
        projectKeys: projects.map((p) => p.key),
        issueHref: (issue) => appHref(`/issues/${issue}`),
        onIssue: (issue) => navigate(`/issues/${issue}`),
        onPath: (path) => navigate(path),
      }}
      loading={openId !== undefined && conversation === null}
      error={openId !== undefined ? thread.error : list.error}
      notice={
        <AssistantNotice
          notice={shown.notice}
          runners={runners}
          facts={shown.facts}
          now={now}
          retry={
            conversation && shown.retryTurn
              ? { conversationId: conversation.id, text: shown.retryTurn.text, restart }
              : null
          }
          onMove={carryOn}
        />
      }
      empty={
        openId !== undefined || shown.notice?.kind === 'none' ? null : noRunner ? (
          <NoRunner />
        ) : (
          <p className="text-muted">Ask about the board or the code. The answer is written here.</p>
        )
      }
      logRef={logRef}
      onScroll={onLogScroll}
    >
      {composerBox}
    </AssistantThread>
  );

  return (
    <div className={`hatch-assistant${isPhone ? ' hatch-assistant--phone' : ''}`}>
      {isPhone ? (
        threadShown ? (
          open
        ) : (
          <>
            {rows}
            {list.error && <p className="text-muted hatch-assistant-list__none">{list.error}</p>}
            {noRunner ? (
              <div className="hatch-assistant-none">
                <NoRunner />
                {wallOff && <p className="hatch-assistant-note">{WALL_OFF_NOTE}</p>}
              </div>
            ) : (
              composerBox
            )}
          </>
        )
      ) : (
        <>
          {rows}
          {open}
          <AssistantRunnerCard
            runner={cardRunner}
            usage={usage}
            totals={
              conversation && {
                turns: turns.length,
                tokens: conversation.tokens,
                cost: conversation.cost,
                createdAt: conversation.createdAt,
              }
            }
            wallOff={wallOff}
            now={now}
            touched={touchedBy(thread.receipts)}
            takeover={conversation && (conversation.takeover || conversation.runnerState !== 'off') ? view : null}
            onTake={openOffer}
            onGive={() => void takeover.give()}
          />
        </>
      )}
      <DeleteConversationDialog
        title={conversationTitle(conversation?.title)}
        open={deleting !== null && deleting.id === openId}
        busy={deleting?.busy ?? false}
        error={deleting?.error ?? null}
        onClose={() => setDeleting(null)}
        onConfirm={() => void remove()}
      />
    </div>
  );
}
