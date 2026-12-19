import { useEffect, useLayoutEffect, useRef, useState } from 'react';
import { Link, useNavigate, useParams } from 'react-router-dom';
import { Button, EmptyState, Modal } from '@hatch/ui';
import {
  deleteConversation,
  markConversationSeen,
  renameConversation,
  sendConversationMessage,
  startConversation,
  stopConversation,
} from '../api/client';
import { AssistantComposer } from '../components/AssistantComposer';
import { AssistantList } from '../components/AssistantList';
import { AssistantRunnerCard, WALL_OFF_NOTE, type CardRunner } from '../components/AssistantRunnerCard';
import { AssistantThread, RunnerChip, RunnerPicker } from '../components/AssistantThread';
import { announceAssistantSeen } from '../lib/assistantSeen';
import { appHref } from '../lib/basename';
import { conversationTitle, turnsOf } from '../lib/conversationLines';
import { message } from '../lib/errors';
import { useConversation } from '../lib/useConversation';
import { useConversationList } from '../lib/useConversationList';
import { useMe } from '../lib/useMe';
import { usePageTitle } from '../lib/usePageTitle';
import { useProjects } from '../lib/useProjects';
import { useUtilization } from '../lib/useUtilization';
import { usePhone } from '../lib/viewport';

/** The draft, the error and the unsent message of the box that starts a conversation. */
const NEW = 'new';

/** How near the foot of the log counts as being at it, in px. */
const FOOT_SLACK = 48;

interface Pending {
  key: string;
  text: string;
  /** The last line there was when it was sent: its own line comes after. */
  after: number;
}

export function NoRunner() {
  return (
    <EmptyState
      message="You have no runner yet"
      action={
        <Button as={Link} to="/runner" variant="primary">
          Get the runner
        </Button>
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
  const isPhone = usePhone();
  const { me } = useMe();
  const { projects } = useProjects();
  const { reading: usage } = useUtilization();
  const { setTitle } = usePageTitle();
  const list = useConversationList();
  const thread = useConversation(id);

  const [picked, setPicked] = useState<string | null>(null);
  const [drafts, setDrafts] = useState<Record<string, string>>({});
  const [errors, setErrors] = useState<Record<string, string | null>>({});
  const [pending, setPending] = useState<Pending | null>(null);
  const [sending, setSending] = useState(false);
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
  const turns = conversation ? turnsOf(events, conversation.state) : [];

  const arrived =
    pending !== null && pending.key === openId && events.some((e) => e.kind === 'user' && e.id > pending.after);
  const unsent = pending !== null && pending.key === key && !arrived ? pending.text : null;
  useEffect(() => {
    if (arrived) setPending(null);
  }, [arrived]);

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
  const { restart } = thread;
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
  const known = `${lastEvent} ${conversation?.id} ${conversation?.state} ${me?.kind} ${projects.length} ${errors[key]}`;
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

  const runners = list.runners;
  const runner = runners?.find((r) => r.name === picked) ?? runners?.[0] ?? null;
  const noRunner = runners !== null && runners.length === 0;

  const setDraft = (at: string, text: string) => setDrafts((held) => ({ ...held, [at]: text }));
  const setError = (at: string, text: string | null) => setErrors((held) => ({ ...held, [at]: text }));

  const send = async () => {
    const text = drafts[key] ?? '';
    if (text.trim() === '' || sending || (openId === undefined && runner === null)) return;

    setSending(true);
    setError(key, null);
    setDraft(key, '');
    const after = openId === undefined ? 0 : lastEvent;
    setPending({ key, text, after });
    atFoot.current = true;

    let target = openId;
    try {
      if (target === undefined) target = (await startConversation(runner!.name)).id;
      await sendConversationMessage(target, text);
      setPending({ key: target, text, after });
      if (openId === undefined) navigate(`/assistant/${target}`);
      else restart();
      void list.reload();
    } catch (err) {
      setPending(null);
      /* A conversation started for a message that was then refused is where the draft goes. */
      const home = target ?? NEW;
      /* Ahead of anything typed since, so neither is lost. */
      setDrafts((held) => ({ ...held, [home]: held[home] ? `${text}\n${held[home]}` : text }));
      setError(home, message(err));
      if (openId === undefined && target !== undefined) {
        navigate(`/assistant/${target}`);
        void list.reload();
      }
    } finally {
      setSending(false);
    }
  };

  const stop = async () => {
    if (openId === undefined) return;
    setError(key, null);
    try {
      await stopConversation(openId);
    } catch (err) {
      setError(key, message(err));
    }
    restart();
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
      : conversation?.runner && <RunnerChip name={conversation.runner} state={conversation.runnerState} />;

  const offWhy = openId === undefined && runner?.state === 'off' ? runner.why : null;
  const composer =
    openId === undefined && noRunner ? null : (
      <AssistantComposer
        value={drafts[key] ?? ''}
        placeholder={
          openId === undefined
            ? `Ask ${runner?.name ?? 'your runner'} something new…`
            : `Message ${conversation?.runner || 'the runner'}…`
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
        sending={sending}
        disabled={openId === undefined ? runner === null || runner.state === 'off' : conversation === null}
        error={errors[key] ?? null}
        notes={[...(offWhy ? [offWhy] : []), ...(isPhone && wallOff ? [WALL_OFF_NOTE] : [])]}
        onChange={(text) => setDraft(key, text)}
        onSend={() => void send()}
        onStop={() => void stop()}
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
      pending={unsent}
      context={{
        state: conversation?.state ?? 'queued',
        runner: conversation?.runner ?? runner?.name ?? '',
        runnerState: conversation?.runnerState ?? runner?.state ?? 'off',
        now,
        projectKeys: projects.map((p) => p.key),
        issueHref: (issue) => appHref(`/issues/${issue}`),
        onIssue: (issue) => navigate(`/issues/${issue}`),
      }}
      loading={openId !== undefined && conversation === null}
      error={openId !== undefined ? thread.error : list.error}
      empty={
        openId !== undefined ? null : noRunner ? (
          <NoRunner />
        ) : (
          <p className="text-muted">Ask about the board or the code. The answer is written here.</p>
        )
      }
      logRef={logRef}
      onScroll={onLogScroll}
    >
      {composer}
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
              composer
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
