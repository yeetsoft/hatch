import { useEffect, useId, useState } from 'react';
import { Button, Card, Modal, Text } from '@hatch/ui';
import {
  getChatMembers,
  getChatSuggestion,
  getConversationRunners,
  linkChatMember,
  setChatLinkSwitches,
  unlinkChat,
} from '../api/client';
import {
  ASK_EACH_TIME,
  ASSISTANT_RUNNER_HINT,
  ASSISTANT_RUNNER_LABEL,
  chatSectionApplies,
  filterMembers,
  LINKS_OFF_WORDS,
  memberWords,
  refusalLine,
  refusalWords,
  RUNNER_FAILURES_HINT,
  runnerMenuApplies,
  runnerOption,
  saveAssistantRunner,
  saveRunnerFailures,
  saveStuckTickets,
  standing,
  STUCK_TICKETS_HINT,
} from '../lib/chatLinks';
import type { ConfirmOutcome } from '../lib/chatLinks';
import type { ConversationRunner, MeChat, MeChatLink, MeChatMember, MeChatWorkspace } from '../types';

/** The two switches on a linked row. */
type SwitchField = 'runnerFailures' | 'stuckTickets';

/**
 * A person's Slack links, on the Settings page: one row per workspace with where
 * the link stands, and *Link* or *Unlink*. Drawn only where there is a workspace
 * to link in.
 *
 * *Link* asks the server for the member whose email the person signed in with.
 * Offered one, they link as that member or pick someone else; offered none, they
 * go straight to the picker. The server then sends that member a message with a
 * link in it, and the row reads *waiting* until it is opened.
 *
 * `notice` is what the confirm page says happened, drawn above the rows.
 * `onChanged` reloads the list after every write.
 */
export function ChatAccountsCard({
  chat,
  notice = null,
  now,
  onChanged,
}: {
  chat: MeChat | null;
  notice?: ConfirmOutcome | null;
  now: number;
  onChanged: () => void;
}) {
  const [linking, setLinking] = useState<number | null>(null);
  const [unlinkOf, setUnlinkOf] = useState<{ workspace: MeChatWorkspace; link: MeChatLink } | null>(null);
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);
  const [saving, setSaving] = useState<number | null>(null);
  const [pending, setPending] = useState<{ id: number; field: SwitchField; on: boolean } | null>(null);
  const [pendingRunner, setPendingRunner] = useState<{ id: number; name: string } | null>(null);
  // The person's runners, read once when a link is confirmed. Null until read, and after a read that failed:
  // the menu is drawn from a list, so no list is no menu.
  const [runners, setRunners] = useState<ConversationRunner[] | null>(null);
  const anyLinked = chat?.workspaces.some((w) => w.link?.state === 'linked') ?? false;

  // Keeps the optimistic value on screen until the reload onChanged() triggers
  // brings a link whose own value for that switch agrees with it, so the switch never
  // flashes back to the old value while the list is still in flight.
  useEffect(() => {
    if (!pending || !chat) return;
    const current = chat.workspaces.find((w) => w.link?.id === pending.id)?.link;
    if (current && current[pending.field] === pending.on) setPending(null);
  }, [chat, pending]);

  useEffect(() => {
    if (!pendingRunner || !chat) return;
    const current = chat.workspaces.find((w) => w.link?.id === pendingRunner.id)?.link;
    if (current && (current.assistantRunner ?? '') === pendingRunner.name) setPendingRunner(null);
  }, [chat, pendingRunner]);

  useEffect(() => {
    if (!anyLinked) return;
    let live = true;
    getConversationRunners()
      .then((list) => live && setRunners(list))
      .catch(() => live && setRunners(null));
    return () => {
      live = false;
    };
  }, [anyLinked]);

  if (!chatSectionApplies(chat)) {
    return notice ? <ChatLinkNotice notice={notice} /> : null;
  }

  async function unlink(link: MeChatLink) {
    setBusy(true);
    try {
      await unlinkChat(link.id);
      setFailure(null);
    } catch (err) {
      setFailure(refusalWords(err));
    } finally {
      setBusy(false);
      setUnlinkOf(null);
      onChanged();
    }
  }

  async function switchRunnerFailures(link: MeChatLink, on: boolean) {
    setFailure(null);
    setSaving(link.id);
    setPending({ id: link.id, field: 'runnerFailures', on });
    const result = await saveRunnerFailures(link, on, setChatLinkSwitches);
    setSaving(null);
    if (result.ok) {
      onChanged();
    } else {
      setPending(null);
      setFailure(result.words);
    }
  }

  async function switchStuckTickets(link: MeChatLink, on: boolean) {
    setFailure(null);
    setSaving(link.id);
    setPending({ id: link.id, field: 'stuckTickets', on });
    const result = await saveStuckTickets(link, on, setChatLinkSwitches);
    setSaving(null);
    if (result.ok) {
      onChanged();
    } else {
      setPending(null);
      setFailure(result.words);
    }
  }

  async function chooseRunner(link: MeChatLink, name: string) {
    setFailure(null);
    setSaving(link.id);
    setPendingRunner({ id: link.id, name });
    const result = await saveAssistantRunner(link, name, setChatLinkSwitches);
    setSaving(null);
    if (result.ok) {
      onChanged();
    } else {
      setPendingRunner(null);
      setFailure(result.words);
    }
  }

  return (
    <>
      {notice && <ChatLinkNotice notice={notice} />}
      <Card>
        <h2 className="hatch-section-title">Slack accounts</h2>
        <p className="text-muted">
          Link your Slack account so Hatch knows which Slack member is you. Hatch sends that member a message with a
          link in it, and the account is linked once you open it.
        </p>
        {!chat.linksOn && <p>{LINKS_OFF_WORDS}</p>}
        <ul className="hatch-slack-accounts">
          {chat.workspaces.map((workspace) => {
            const link = workspace.link;
            const pendingHere = link !== null && pending?.id === link.id ? pending : null;
            const runnerFailuresChecked = pendingHere?.field === 'runnerFailures' ? pendingHere.on : (link?.runnerFailures ?? false);
            const stuckTicketsChecked = pendingHere?.field === 'stuckTickets' ? pendingHere.on : (link?.stuckTickets ?? false);
            return (
              <AccountRow
                key={workspace.id}
                workspace={workspace}
                linksOn={chat.linksOn}
                now={now}
                open={linking === workspace.id}
                runnerFailuresChecked={runnerFailuresChecked}
                runnerFailuresSaving={link !== null && saving === link.id}
                onSwitchRunnerFailures={(on) => link && void switchRunnerFailures(link, on)}
                stuckTicketsChecked={stuckTicketsChecked}
                stuckTicketsSaving={link !== null && saving === link.id}
                onSwitchStuckTickets={(on) => link && void switchStuckTickets(link, on)}
                runners={runners}
                assistantRunner={pendingRunner !== null && link?.id === pendingRunner.id ? pendingRunner.name : (link?.assistantRunner ?? '')}
                assistantRunnerSaving={link !== null && saving === link.id}
                onChooseRunner={(name) => link && void chooseRunner(link, name)}
                onLink={() => {
                  setFailure(null);
                  setLinking(workspace.id);
                }}
                onClose={() => setLinking(null)}
                onUnlink={(l) => setUnlinkOf({ workspace, link: l })}
                onLinked={() => {
                  setLinking(null);
                  onChanged();
                }}
              />
            );
          })}
        </ul>
        {failure && <p className="text-danger">{failure}</p>}
      </Card>
      <UnlinkDialog
        target={unlinkOf}
        busy={busy}
        onClose={() => setUnlinkOf(null)}
        onConfirm={(link) => void unlink(link)}
      />
    </>
  );
}

/** What the confirm page says: the member linked, or why it did not work. */
export function ChatLinkNotice({ notice }: { notice: ConfirmOutcome }) {
  return (
    <p role="status" className={notice.failed ? 'text-danger' : undefined}>
      {notice.words}
    </p>
  );
}

/** One workspace: its name, where the link stands, the buttons that fit, and - on a linked
    row - the Runner failures and Stuck tickets switches and what Slack last said when it refused the account. */
export function AccountRow({
  workspace,
  linksOn,
  now,
  open,
  runnerFailuresChecked,
  runnerFailuresSaving,
  onSwitchRunnerFailures,
  stuckTicketsChecked,
  stuckTicketsSaving,
  onSwitchStuckTickets,
  runners = null,
  assistantRunner = '',
  assistantRunnerSaving = false,
  onChooseRunner = () => {},
  onLink,
  onClose,
  onUnlink,
  onLinked,
}: {
  workspace: MeChatWorkspace;
  linksOn: boolean;
  now: number;
  open: boolean;
  runnerFailuresChecked: boolean;
  runnerFailuresSaving: boolean;
  onSwitchRunnerFailures: (on: boolean) => void;
  stuckTicketsChecked: boolean;
  stuckTicketsSaving: boolean;
  onSwitchStuckTickets: (on: boolean) => void;
  /** The person's runners, or null while unread or where reading them failed. The menu needs two. */
  runners?: ConversationRunner[] | null;
  /** The chosen runner's name, or an empty string for *Ask me each time*. */
  assistantRunner?: string;
  assistantRunnerSaving?: boolean;
  onChooseRunner?: (name: string) => void;
  onLink: () => void;
  onClose: () => void;
  onUnlink: (link: MeChatLink) => void;
  onLinked: () => void;
}) {
  const state = standing(workspace, now);
  const link = workspace.link;
  const hintId = useId();
  const stuckHintId = useId();
  const runnerHintId = useId();
  const line = link ? refusalLine(link) : null;
  return (
    <li className="hatch-slack-account">
      <div className="hatch-slack-account__head">
        <div className="hatch-slack-account__who">
          <strong>{workspace.name}</strong>
          <span className="text-muted">{state.words}</span>
        </div>
        <div className="hatch-slack-account__actions">
          {linksOn && state.canLink && (
            <Button onClick={onLink} disabled={open}>
              Link
            </Button>
          )}
          {link && state.canUnlink && <Button onClick={() => onUnlink(link)}>Unlink</Button>}
        </div>
      </div>
      {link && link.state === 'linked' && (
        <div className="hatch-slack-account__option">
          <label>
            <input
              type="checkbox"
              checked={runnerFailuresChecked}
              disabled={runnerFailuresSaving}
              aria-describedby={hintId}
              onChange={(e) => onSwitchRunnerFailures(e.target.checked)}
            />
            Runner failures
          </label>
          <Text tone="muted" as="span" id={hintId} className="hatch-slack-account__hint">
            {RUNNER_FAILURES_HINT}
          </Text>
          <label>
            <input
              type="checkbox"
              checked={stuckTicketsChecked}
              disabled={stuckTicketsSaving}
              aria-describedby={stuckHintId}
              onChange={(e) => onSwitchStuckTickets(e.target.checked)}
            />
            Stuck tickets
          </label>
          <Text tone="muted" as="span" id={stuckHintId} className="hatch-slack-account__hint">
            {STUCK_TICKETS_HINT}
          </Text>
          {runnerMenuApplies(runners) && (
            <div className="hatch-slack-account__runner">
              <label>
                {ASSISTANT_RUNNER_LABEL}
                <select
                  value={assistantRunner}
                  disabled={assistantRunnerSaving}
                  aria-describedby={runnerHintId}
                  onChange={(e) => onChooseRunner(e.target.value)}
                >
                  <option value="">{ASK_EACH_TIME}</option>
                  {runners?.map((r) => (
                    <option key={r.name} value={r.name}>
                      {runnerOption(r)}
                    </option>
                  ))}
                </select>
              </label>
              <Text tone="muted" as="span" id={runnerHintId} className="hatch-slack-account__hint">
                {ASSISTANT_RUNNER_HINT}
              </Text>
            </div>
          )}
          {line && <p className="text-muted">{line}</p>}
        </div>
      )}
      {open && <LinkFlow workspace={workspace} onClose={onClose} onLinked={onLinked} />}
    </li>
  );
}

type Phase = 'asking' | 'suggested' | 'picking';

/** Asking who the person is, then offering a member or the picker. */
function LinkFlow({
  workspace,
  onClose,
  onLinked,
}: {
  workspace: MeChatWorkspace;
  onClose: () => void;
  onLinked: () => void;
}) {
  const [phase, setPhase] = useState<Phase>('asking');
  const [suggested, setSuggested] = useState<MeChatMember | null>(null);
  const [members, setMembers] = useState<MeChatMember[] | null>(null);
  const [busy, setBusy] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);

  function pick() {
    setPhase('picking');
    setFailure(null);
    // Read once, when the picker opens; typing filters what is already here.
    getChatMembers(workspace.id)
      .then(setMembers)
      .catch((err) => setFailure(refusalWords(err)));
  }

  useEffect(() => {
    let live = true;
    getChatSuggestion(workspace.id)
      .then((s) => {
        if (!live) return;
        if (s.member) {
          setSuggested(s.member);
          setPhase('suggested');
        } else {
          pick();
        }
      })
      .catch((err) => live && setFailure(refusalWords(err)));
    return () => {
      live = false;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once per opening
  }, [workspace.id]);

  async function choose(member: MeChatMember) {
    setBusy(true);
    try {
      await linkChatMember(workspace.id, member.id);
      onLinked();
    } catch (err) {
      setFailure(refusalWords(err));
      setBusy(false);
    }
  }

  return (
    <div className="hatch-slack-flow">
      {phase === 'asking' && !failure && <p className="text-muted">Looking for your Slack account…</p>}
      {phase === 'suggested' && suggested && (
        <SuggestionPrompt
          workspaceName={workspace.name}
          member={suggested}
          busy={busy}
          onAccept={() => void choose(suggested)}
          onOther={pick}
        />
      )}
      {phase === 'picking' && <MemberPicker members={members} busy={busy} onChoose={(m) => void choose(m)} />}
      {failure && <p className="text-danger">{failure}</p>}
      <div className="hatch-form-actions">
        <Button onClick={onClose}>Cancel</Button>
      </div>
    </div>
  );
}

/** The member Hatch found by the person's email: link as them, or pick another. */
export function SuggestionPrompt({
  workspaceName,
  member,
  busy,
  onAccept,
  onOther,
}: {
  workspaceName: string;
  member: MeChatMember;
  busy: boolean;
  onAccept: () => void;
  onOther: () => void;
}) {
  const words = memberWords(member);
  return (
    <div>
      <p>
        Is <strong>{words.name}</strong>
        {words.displayName && <span className="text-muted"> ({words.displayName})</span>} you on {workspaceName}?
      </p>
      <div className="hatch-form-actions">
        <Button variant="primary" loading={busy} onClick={onAccept}>
          Link as {words.name}
        </Button>
        <Button disabled={busy} onClick={onOther}>
          Pick someone else
        </Button>
      </div>
    </div>
  );
}

/** Every Slack member in the workspace, filtered in the browser as the person types. */
export function MemberPicker({
  members,
  busy,
  initialQuery = '',
  onChoose,
}: {
  members: MeChatMember[] | null;
  busy: boolean;
  initialQuery?: string;
  onChoose: (member: MeChatMember) => void;
}) {
  const [query, setQuery] = useState(initialQuery);
  if (members === null) return <p className="text-muted">Reading the members…</p>;
  const shown = filterMembers(members, query);
  return (
    <div className="hatch-slack-picker">
      <label>
        <span className="text-muted">Find yourself</span>
        <input
          type="search"
          value={query}
          placeholder="Type a name"
          autoComplete="off"
          spellCheck={false}
          onChange={(e) => setQuery(e.target.value)}
        />
      </label>
      {shown.length === 0 ? (
        <p className="text-muted">Nobody matches.</p>
      ) : (
        <ul className="hatch-slack-members">
          {shown.map((member) => {
            const words = memberWords(member);
            return (
              <li key={member.id}>
                <button type="button" disabled={busy} onClick={() => onChoose(member)}>
                  <span>{words.name}</span>
                  {words.displayName && <span className="text-muted">{words.displayName}</span>}
                </button>
              </li>
            );
          })}
        </ul>
      )}
    </div>
  );
}

/** Asks before a link is removed. Shaped as the Chat page's remove dialog is, but
    for a link, not a workspace. */
export function UnlinkDialog({
  target,
  busy,
  onClose,
  onConfirm,
}: {
  target: { workspace: MeChatWorkspace; link: MeChatLink } | null;
  busy: boolean;
  onClose: () => void;
  onConfirm: (link: MeChatLink) => void;
}) {
  return (
    <Modal open={target !== null} onClose={onClose} title={`Unlink ${target?.workspace.name ?? ''}?`}>
      {target && (
        <div className="hatch-claim-clear">
          <p>
            Hatch will stop treating {target.link.memberName} as you on {target.workspace.name}. Nothing in Slack itself
            is touched, and you can link again whenever you like.
          </p>
          <div className="hatch-form-actions">
            <Button onClick={onClose}>Leave it</Button>
            <Button variant="danger" loading={busy} onClick={() => onConfirm(target.link)}>
              Unlink
            </Button>
          </div>
        </div>
      )}
    </Modal>
  );
}
