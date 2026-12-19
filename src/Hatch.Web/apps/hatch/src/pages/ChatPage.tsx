import { Fragment, type FormEvent, type ReactNode, useCallback, useEffect, useMemo, useState } from 'react';
import { Button, Card, EmptyState, Field, Modal, PageHeader, Text } from '@hatch/ui';
import {
  createChatWorkspace,
  deleteChatWorkspace,
  getChatDelivery,
  getChatManifest,
  getChatManifestChanges,
  getChatWorkspaces,
  removeChatAppToken,
  replaceChatToken,
  getStatuses,
  setChatAppToken,
  setChatFilingColumn,
  setChatFilingEmoji,
  setChatJoinPublicChannels,
  setChatTypeEmoji,
} from '../api/client';
import { ChatBindings } from '../components/ChatBindings';
import { ChatRooms } from '../components/ChatRooms';
import { CopyMarkdownButton } from '../components/CopyMarkdownButton';
import { SettingNote } from '../components/SettingNote';
import { sortWorkspaces } from '../lib/chatOrder';
import { agoPhrase } from '../lib/claim';
import { message } from '../lib/errors';
import { facetClass } from '../lib/facet';
import { POLL_MS } from '../lib/refresh';
import { mergeSlackManifest, type ManifestMerge as MergeOutcome } from '../lib/slackManifest';
import { useLoaded } from '../lib/useLoaded';
import { useProjects } from '../lib/useProjects';
import type { ChatDelivery, ChatManifestAddition, ChatWorkspace, ChatWorkspaceDelivery, Project, Status } from '../types';

/**
 * An Admin's view of the chat workspaces Hatch is connected to: connect one by
 * pasting its bot token, replace a token, remove a workspace, copy the app
 * manifest a new app is created from, and see what an existing app lacks of it.
 *
 * The server checks every token with the chat service and answers with the
 * workspace's own name, so this page asks for nothing but the token. A token is
 * typed into a password input, cleared after every attempt whether or not it
 * worked, and never shown again: the server sends back only whether it holds
 * one.
 */
export function ChatPage() {
  const [workspaces, setWorkspaces] = useState<ChatWorkspace[] | null>(null);
  const { projects } = useProjects();
  const [manifest, setManifest] = useState<string | null>(null);
  const [failure, setFailure] = useState<string | null>(null);
  const [addFailure, setAddFailure] = useState<string | null>(null);
  const [token, setToken] = useState('');
  const [pending, setPending] = useState<ChatWorkspace | null>(null);
  const [busy, setBusy] = useState(false);
  const ordered = useMemo(() => sortWorkspaces(workspaces ?? []), [workspaces]);
  // What is waiting and what Slack last said move every few seconds, so they
  // are their own read, kept fresh while the page is on screen.
  const { data: delivery, reload: reloadDelivery } = useLoaded<ChatDelivery>(getChatDelivery, { everyMs: POLL_MS });
  const { data: statuses } = useLoaded<Status[]>(getStatuses);

  const load = useCallback(async () => {
    try {
      setWorkspaces(await getChatWorkspaces());
    } catch (err) {
      setFailure(message(err));
    }
  }, []);

  // After a write that can change what is waiting: a new workspace, a new
  // token, a removal.
  const loadAll = useCallback(async () => {
    await Promise.all([load(), reloadDelivery()]);
  }, [load, reloadDelivery]);

  useEffect(() => {
    void load();
    getChatManifest()
      .then((m) => setManifest(m.manifest))
      .catch((err) => setFailure(message(err)));
  }, [load]);

  async function connect(e: FormEvent) {
    e.preventDefault();
    if (token.trim() === '') return;
    const typed = token;
    // Cleared before the answer, so the secret is not left in the box while the
    // service is asked, and is gone whether the answer is yes or no.
    setToken('');
    setBusy(true);
    try {
      await createChatWorkspace(typed);
      setAddFailure(null);
    } catch (err) {
      setAddFailure(message(err));
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  async function replace(workspace: ChatWorkspace, typed: string) {
    setBusy(true);
    try {
      await replaceChatToken(workspace.id, typed);
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  async function setAppToken(workspace: ChatWorkspace, typed: string) {
    setBusy(true);
    try {
      await setChatAppToken(workspace.id, typed);
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  async function setTypeEmoji(workspace: ChatWorkspace, pattern: string) {
    setBusy(true);
    try {
      await setChatTypeEmoji(workspace.id, pattern);
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  async function setFilingColumn(workspace: ChatWorkspace, statusId: number | null) {
    setBusy(true);
    try {
      await setChatFilingColumn(workspace.id, statusId);
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  async function setFilingEmoji(workspace: ChatWorkspace, name: string) {
    setBusy(true);
    try {
      await setChatFilingEmoji(workspace.id, name);
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  async function setJoinPublicChannels(workspace: ChatWorkspace, on: boolean) {
    setBusy(true);
    try {
      await setChatJoinPublicChannels(workspace.id, on);
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  // No dialog: an app-level token costs nothing to paste again.
  async function removeAppToken(workspace: ChatWorkspace) {
    setBusy(true);
    try {
      await removeChatAppToken(workspace.id);
      setFailure(null);
    } catch (err) {
      setFailure(message(err));
    } finally {
      setBusy(false);
      await loadAll();
    }
  }

  function bound(workspace: ChatWorkspace, projectIds: number[]) {
    setWorkspaces((rows) => rows?.map((w) => (w.id === workspace.id ? { ...w, projectIds } : w)) ?? rows);
  }

  async function remove(workspace: ChatWorkspace) {
    setBusy(true);
    try {
      await deleteChatWorkspace(workspace.id);
      setFailure(null);
    } catch (err) {
      setFailure(message(err));
    } finally {
      setBusy(false);
      setPending(null);
      await loadAll();
    }
  }

  return (
    <div className="hatch-page">
      <PageHeader
        title="Chat"
        description="The chat workspaces Hatch is connected to, the projects each is bound to, and the rooms it posts to. A test message is the only thing posted from here."
      />

      <Card>
        <ManifestBlock manifest={manifest} workspaces={ordered} />
      </Card>

      <Card>
        <AddTokenForm token={token} busy={busy} failure={addFailure} onToken={setToken} onSubmit={(e) => void connect(e)} />
      </Card>

      {failure && <p className="text-danger">{failure}</p>}

      {delivery && !delivery.linksOn && (
        <Card>
          <LinksOffNote />
        </Card>
      )}

      {workspaces?.length === 0 && <EmptyState message="No workspace is connected." />}

      {ordered.map((workspace) => (
        <Fragment key={workspace.id}>
          <WorkspaceCard
            workspace={workspace}
            projects={projects}
            delivery={delivery?.workspaces.find((d) => d.workspaceId === workspace.id)}
            now={new Date()}
            busy={busy}
            onBound={bound}
            onReplace={replace}
            onSetAppToken={setAppToken}
            onRemoveAppToken={removeAppToken}
            onSetTypeEmoji={setTypeEmoji}
            statuses={statuses ?? []}
            onSetFilingColumn={setFilingColumn}
            onSetFilingEmoji={setFilingEmoji}
            onSetJoinPublicChannels={setJoinPublicChannels}
            onRemove={setPending}
          />
          <Card>
            <h2 className="hatch-chat-heading">Rooms on {workspace.name}</h2>
            <ChatRooms workspace={workspace} projects={projects} />
          </Card>
        </Fragment>
      ))}

      <RemoveDialog workspace={pending} busy={busy} onClose={() => setPending(null)} onConfirm={(w) => void remove(w)} />
    </div>
  );
}

/** The app manifest, to paste into the chat service's "create an app from a
    manifest" screen. A read-only block, so it stays selectable where the
    clipboard button is not drawn. An app already made is not given this text,
    which would rename it: with a workspace connected, a second button shows
    what each app lacks. */
export function ManifestBlock({ manifest, workspaces }: { manifest: string | null; workspaces?: ChatWorkspace[] | null }) {
  const [showingNew, setShowingNew] = useState(false);
  const connected = sortWorkspaces(workspaces ?? []);

  return (
    <div>
      <h2 className="hatch-chat-heading">App manifest</h2>
      <p>
        Paste this into Slack&apos;s &ldquo;create an app from a manifest&rdquo; screen. Once the app is installed to the
        workspace, copy its bot token from the app&apos;s install page and connect it below.
      </p>
      {manifest === null ? (
        <Text tone="muted">Reading the manifest…</Text>
      ) : (
        <>
          <pre className="hatch-chat-manifest" aria-label="App manifest">
            {manifest}
          </pre>
          <div className="hatch-form-actions">
            <CopyMarkdownButton markdown={manifest} label="Copy manifest for a new app" />
            {connected.length > 0 && (
              <button
                type="button"
                className={facetClass(showingNew)}
                aria-expanded={showingNew}
                onClick={() => setShowingNew((shown) => !shown)}
              >
                What&apos;s new in the manifest
              </button>
            )}
          </div>
          {showingNew &&
            connected.map((workspace) => <ManifestChanges key={workspace.id} workspace={workspace} manifest={manifest} />)}
        </>
      )}
    </div>
  );
}

/** One workspace's read of what its app lacks, asked for when it is shown and
    again when the tab is focused, as after installing the app in Slack. */
function ManifestChanges({ workspace, manifest }: { workspace: ChatWorkspace; manifest: string | null }) {
  const load = useCallback(() => getChatManifestChanges(workspace.id), [workspace.id]);
  const { data, error } = useLoaded(load);

  return (
    <ManifestChangesView name={workspace.name} additions={data?.additions ?? null} failure={error}>
      <ManifestMergeBox name={workspace.name} manifest={manifest} />
    </ManifestChangesView>
  );
}

/** The lines to add to one workspace's app, each block headed by its place in
    the manifest; or that there is nothing to add; or why that is not known.
    `children` holds the paste-and-merge box, shown in every state. */
export function ManifestChangesView({
  name,
  additions,
  failure,
  children,
}: {
  name: string;
  additions: ChatManifestAddition[] | null;
  failure: string | null;
  children?: ReactNode;
}) {
  return (
    <section className="hatch-chat-changes" aria-label={`What's new for ${name}`}>
      <h3 className="hatch-chat-heading">{name}</h3>
      {failure !== null ? (
        <p className="text-danger">{failure}</p>
      ) : additions === null ? (
        <Text tone="muted">Asking what the app has…</Text>
      ) : additions.length === 0 ? (
        <p>This app has everything. There is nothing to add.</p>
      ) : (
        <>
          <p>
            Add these lines to your app&apos;s own manifest in Slack, where each heading says. Change nothing else, then
            install the app again. Slack tells Hatch only the app&apos;s permissions, so an event or feature is listed
            when the permission it came with is missing. The lines above come from the permissions alone. To merge the
            whole manifest, paste it in the box below.
          </p>
          {additions.map((addition) => (
            <div key={addition.path}>
              <h4 className="hatch-chat-path">{addition.path}</h4>
              <pre className="hatch-chat-manifest" aria-label={addition.path}>
                {addition.lines}
              </pre>
            </div>
          ))}
        </>
      )}
      {children}
    </section>
  );
}

/** A box to paste an existing app's manifest into and merge it with Hatch's
    own, entirely in the browser: no request leaves the page. Clears the last
    result as soon as the text changes, so a stale merge is never read as
    current. Never logs or throws with the pasted text - lib/slackManifest.ts
    says why. */
function ManifestMergeBox({ name, manifest }: { name: string; manifest: string | null }) {
  const [text, setText] = useState('');
  const [outcome, setOutcome] = useState<MergeOutcome | null>(null);

  return (
    <div className="hatch-chat-merge">
      <Field label={`Manifest from Slack for ${name}`}>
        <textarea
          rows={8}
          autoComplete="off"
          spellCheck={false}
          value={text}
          onChange={(e) => {
            setText(e.target.value);
            setOutcome(null);
          }}
        />
      </Field>
      <div className="hatch-form-actions">
        <Button disabled={text.trim() === ''} onClick={() => setOutcome(mergeSlackManifest(text, manifest ?? ''))}>
          Merge
        </Button>
      </div>
      {outcome && <ManifestMergeView name={name} outcome={outcome} />}
    </div>
  );
}

/** What the merge found: the merged manifest and what changed, that there was
    nothing to add, or why it was refused. */
export function ManifestMergeView({ name, outcome }: { name: string; outcome: MergeOutcome }) {
  if (outcome.status === 'refused') return <p className="text-danger">{outcome.words}</p>;
  if (outcome.status === 'nothing-missing') {
    return <p>This manifest has everything Hatch needs. There is nothing to add.</p>;
  }

  return (
    <>
      <pre className="hatch-chat-manifest" aria-label={`Merged manifest for ${name}`}>
        {outcome.text}
      </pre>
      <div className="hatch-form-actions">
        <CopyMarkdownButton markdown={outcome.text} label="Copy merged manifest" />
      </div>
      <ul className="hatch-chat-merge__changes">
        {/* Several changes share a path: each item added to a list is its own
            change at the list's path. The list is built whole on every merge,
            so the position is stable. */}
        {outcome.changes.map((change, index) => (
          <li key={`${change.path}#${index}`}>
            <code>{change.path}</code>: {JSON.stringify(change.value)} ({change.kind})
          </li>
        ))}
      </ul>
    </>
  );
}

/** The one input a workspace needs. A password input so the token is not read
    off a shoulder, with autocomplete off so the browser does not keep it. */
export function AddTokenForm({
  token,
  busy,
  failure,
  onToken,
  onSubmit,
}: {
  token: string;
  busy: boolean;
  failure: string | null;
  onToken: (token: string) => void;
  onSubmit: (e: FormEvent) => void;
}) {
  return (
    <form className="hatch-chat-add" onSubmit={onSubmit}>
      <Field label="Bot token" hint="From the app's install page. Hatch asks the service whose it is and names the workspace itself.">
        <input
          type="password"
          autoComplete="off"
          spellCheck={false}
          value={token}
          onChange={(e) => onToken(e.target.value)}
        />
      </Field>
      {failure && <p className="text-danger">{failure}</p>}
      <div className="hatch-form-actions">
        <Button type="submit" loading={busy} disabled={busy || token.trim() === ''}>
          Connect
        </Button>
      </div>
    </form>
  );
}

/** One connected workspace, as a card: its name, then its settings in named groups, then Remove at
    the foot. A token is never shown: only the word that says whether one is held. */
export function WorkspaceCard({
  workspace,
  projects,
  delivery,
  now,
  busy,
  onBound,
  onReplace,
  onSetAppToken,
  onRemoveAppToken,
  onSetTypeEmoji,
  statuses = [],
  onSetFilingColumn,
  onSetFilingEmoji,
  onSetJoinPublicChannels,
  onRemove,
}: {
  workspace: ChatWorkspace;
  projects: Project[];
  /** What waits to be sent to this workspace; with none, nothing is shown as waiting. */
  delivery?: ChatWorkspaceDelivery;
  now: Date;
  busy: boolean;
  /** The workspace's bound set changed; handed the set the server answered with. */
  onBound: (workspace: ChatWorkspace, projectIds: number[]) => void;
  /** Rejects with the service's sentence when the token is refused. */
  onReplace: (workspace: ChatWorkspace, token: string) => Promise<void>;
  /** Rejects with the service's sentence when the app-level token is refused. */
  onSetAppToken: (workspace: ChatWorkspace, token: string) => Promise<void>;
  onRemoveAppToken: (workspace: ChatWorkspace) => void;
  /** Rejects with the server's sentence when the pattern is refused. */
  onSetTypeEmoji: (workspace: ChatWorkspace, pattern: string) => Promise<void>;
  /** Every column; the ones a ticket may not be born in are left out of the choice. */
  statuses?: Status[];
  /** Null clears the choice. Rejects with the server's sentence when the column is refused. */
  onSetFilingColumn: (workspace: ChatWorkspace, statusId: number | null) => Promise<void>;
  /** Rejects with the server's sentence when the name is refused. */
  onSetFilingEmoji: (workspace: ChatWorkspace, name: string) => Promise<void>;
  /** Rejects with the server's sentence when the change is refused. */
  onSetJoinPublicChannels: (workspace: ChatWorkspace, on: boolean) => Promise<void>;
  onRemove: (workspace: ChatWorkspace) => void;
}) {
  const listens = workspace.hasAppToken || workspace.appTokenUnreadable;

  return (
    <section className="hatch-chat-workspace" aria-label={workspace.name}>
      <Card>
        <h2 className="hatch-section-title hatch-chat-workspace__name">{workspace.name}</h2>

        <Group title="Connection">
          <Field as="div" label="Bot token" hint="Hatch never shows it again">
            <div className="hatch-chat-value">
              {workspace.hasToken ? 'Token set' : <Text tone="muted">No token</Text>}
            </div>
            <ReplaceTokenForm workspace={workspace} busy={busy} onReplace={onReplace} />
          </Field>
          <Field as="div" label="App token" hint="Lets Hatch hear button presses in Slack">
            <AppTokenCell workspace={workspace} busy={busy} onSet={onSetAppToken} onRemove={onRemoveAppToken} />
          </Field>
          {listens && (
            <Field as="div" label="Listening" hint="Whether Hatch has a live connection to Slack">
              <ListenState workspace={workspace} state={delivery} now={now} />
            </Field>
          )}
          <Field as="div" label="Connected">
            <div className="hatch-chat-value">{agoPhrase(workspace.createdAt, now)}</div>
          </Field>
        </Group>

        <Group title="Messages">
          <Field as="div" label="Type emoji" hint={<TypeEmojiHint saved={workspace.typeEmoji ?? ''} />}>
            <TypeEmojiCell workspace={workspace} busy={busy} onSet={onSetTypeEmoji} />
          </Field>
          <Field as="div" label="Sending" hint="Messages waiting, dropped, and what Slack last said">
            {deliveryIsQuiet(delivery) ? (
              <Text tone="muted" className="hatch-chat-value">
                Nothing waiting
              </Text>
            ) : (
              <DeliveryState state={delivery} now={now} />
            )}
          </Field>
        </Group>

        <Group title="Filing">
          <Field as="div" label="Filing emoji" hint="Reacting with it on a message files a ticket">
            <FilingEmojiCell workspace={workspace} busy={busy} onSet={onSetFilingEmoji} />
          </Field>
          <Field as="div" label="Ticket column" hint="Where a ticket filed from chat starts">
            <FilingColumnCell workspace={workspace} statuses={statuses} busy={busy} onSet={onSetFilingColumn} />
          </Field>
          <JoinChannelsCell workspace={workspace} busy={busy} onSet={onSetJoinPublicChannels} />
        </Group>

        <Group title="Projects">
          <ChatBindings workspace={workspace} projects={projects} busy={busy} onChange={onBound} />
        </Group>

        <div className="hatch-chat-workspace__foot">
          <Button variant="danger" disabled={busy} onClick={() => onRemove(workspace)}>
            Remove
          </Button>
        </div>
      </Card>
    </section>
  );
}

/** A headed set of a workspace card's settings. */
function Group({ title, children }: { title: string; children: ReactNode }) {
  return (
    <div className="hatch-chat-group">
      <h3 className="hatch-chat-group__title">{title}</h3>
      {children}
    </div>
  );
}

function lastSaid(state: ChatWorkspaceDelivery): string | null {
  return state.lastSaid && state.lastSaid.trim() !== '' ? state.lastSaid : null;
}

/** Whether DeliveryState would draw nothing: no entry, or nothing waiting, dropped or said. */
export function deliveryIsQuiet(state: ChatWorkspaceDelivery | undefined): boolean {
  return !state || (state.waiting === 0 && state.dropped === 0 && !lastSaid(state));
}

/** What waits to be sent to a workspace, how many messages were dropped, and
    the last sentence Slack refused one with and when. A workspace with none of
    the three draws nothing. */
export function DeliveryState({ state, now }: { state: ChatWorkspaceDelivery | undefined; now: Date }) {
  if (!state || deliveryIsQuiet(state)) return null;
  const said = lastSaid(state);

  return (
    <div className="hatch-chat-delivery">
      {state.waiting > 0 && <span>{state.waiting} waiting</span>}
      {state.dropped > 0 && <span className="text-danger">{state.dropped} dropped</span>}
      {said && (
        <span>
          Slack said: {said}
          {state.lastSaidAt && ` (${agoPhrase(state.lastSaidAt, now)})`}
        </span>
      )}
    </div>
  );
}

/** Whether Hatch is listening to a workspace. Three states, the first drawn by
    AppTokenCell: no app token draws nothing here. A readable token with an open
    connection and no run of failures reads Listening, with when it opened. Any
    other held token reads Not listening, red once it has failed, with when the
    failures began and the sentence Slack gave. An unreadable token's stored
    sentence is Hatch's own, which AppTokenCell already says, so it is not
    drawn as Slack's; and a stale open time on one never reads as listening. */
export function ListenState({
  workspace,
  state,
  now,
}: {
  workspace: ChatWorkspace;
  state: ChatWorkspaceDelivery | undefined;
  now: Date;
}) {
  const unreadable = workspace.appTokenUnreadable;
  if (!workspace.hasAppToken && !unreadable) return null;

  const since = state?.listeningSince ?? null;
  const failing = state?.listenFailingSince ?? null;
  if (!unreadable && since && !failing) {
    return (
      <div className="hatch-chat-listen">
        <span>Listening</span>
        <span>opened {agoPhrase(since, now)}</span>
      </div>
    );
  }

  const said = !unreadable && state?.listenLastSaid && state.listenLastSaid.trim() !== '' ? state.listenLastSaid : null;
  const tried = unreadable || failing || said;

  return (
    <div className="hatch-chat-listen">
      <span className={tried ? 'text-danger' : undefined}>{tried ? 'Not listening' : 'Not listening yet'}</span>
      {failing && <span>first failed {agoPhrase(failing, now)}</span>}
      {said && <span>Slack said: {said}</span>}
    </div>
  );
}

/** Said when no public address is set: a message still names its ticket, with no link. */
export function LinksOffNote() {
  return (
    <p className="hatch-chat-links-note">
      Messages name the ticket with no link. <code>HATCH_PUBLIC_URL</code> sets the address, and with it set they link.
    </p>
  );
}

/** A row's own inline input for a new token. It keeps its typing and its
    refusal to itself, so a refusal appears under the row it belongs to. */
export function ReplaceTokenForm({
  workspace,
  busy,
  onReplace,
}: {
  workspace: ChatWorkspace;
  busy: boolean;
  onReplace: (workspace: ChatWorkspace, token: string) => Promise<void>;
}) {
  const [token, setToken] = useState('');
  const [failure, setFailure] = useState<string | null>(null);

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (token.trim() === '') return;
    const typed = token;
    setToken('');
    try {
      await onReplace(workspace, typed);
      setFailure(null);
    } catch (err) {
      setFailure(message(err));
    }
  }

  return (
    <form className="hatch-chat-replace" onSubmit={(e) => void submit(e)}>
      <input
        type="password"
        autoComplete="off"
        spellCheck={false}
        placeholder="New token"
        aria-label={`New token for ${workspace.name}`}
        value={token}
        onChange={(e) => setToken(e.target.value)}
      />
      <Button type="submit" disabled={busy || token.trim() === ''}>
        Replace token
      </Button>
      {failure && <p className="text-danger hatch-chat-replace__failure">{failure}</p>}
    </form>
  );
}

/** The line under the Type emoji box: which of the two ways a message names a type is in force. */
export function TypeEmojiHint({ saved }: { saved: string }) {
  return (
    <span className="hatch-chat-typeemoji__state">
      {saved
        ? `Posts read shipped :${saved.replace('{type}', 'task')}:. Reacting with :${saved.replace('{type}', 'bug')}: files a bug.`
        : 'Standard emoji, with the type'}
    </span>
  );
}

/** Whether a box's text differs from what is saved. A box nobody has typed in (`null`) never does,
    and the text is compared trimmed, as it is sent. */
export function draftIsDirty(draft: string | null, saved: string): boolean {
  return draft !== null && draft.trim() !== saved;
}

/** How a workspace's messages name an issue's type. Empty is the standard emoji and the word
    ("shipped 🔧 task"); a pattern such as `issue-{type}` is the workspace's own emoji, `:issue-task:`,
    alone, since hovering it in Slack shows its name. The hint under the box says which is in force. */
export function TypeEmojiCell({
  workspace,
  busy,
  onSet,
}: {
  workspace: ChatWorkspace;
  busy: boolean;
  /** Rejects with the server's sentence when the pattern is refused. */
  onSet: (workspace: ChatWorkspace, pattern: string) => Promise<void>;
}) {
  const saved = workspace.typeEmoji ?? '';
  const [draft, setDraft] = useState<string | null>(null);
  const [done, setDone] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);
  const pattern = draft ?? saved;
  const dirty = draftIsDirty(draft, saved);

  async function submit(e: FormEvent) {
    e.preventDefault();
    try {
      await onSet(workspace, pattern.trim());
      setDraft(null);
      setDone(true);
      setFailure(null);
    } catch (err) {
      setDone(false);
      setFailure(message(err));
    }
  }

  return (
    <form className="hatch-chat-replace hatch-chat-replace--row" onSubmit={(e) => void submit(e)}>
      <input
        type="text"
        autoComplete="off"
        spellCheck={false}
        placeholder="issue-{type}"
        aria-label={`Type emoji for ${workspace.name}`}
        value={pattern}
        onChange={(e) => {
          setDraft(e.target.value);
          setDone(false);
        }}
      />
      <Button type="submit" disabled={busy || pattern.trim() === saved}>
        Save
      </Button>
      <SettingNote dirty={dirty} saved={done} failure={failure} failureClassName="hatch-chat-replace__failure" />
    </form>
  );
}

/** The emoji that files a ticket from a message: adding it as a reaction to a message files that
    message's text. "Off" while none is set, since no emoji then files anything. */
export function FilingEmojiCell({
  workspace,
  busy,
  onSet,
}: {
  workspace: ChatWorkspace;
  busy: boolean;
  /** Rejects with the server's sentence when the name is refused. */
  onSet: (workspace: ChatWorkspace, name: string) => Promise<void>;
}) {
  const saved = workspace.filingEmoji ?? '';
  const [draft, setDraft] = useState<string | null>(null);
  const [done, setDone] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);
  const name = draft ?? saved;
  const dirty = draftIsDirty(draft, saved);

  async function submit(e: FormEvent) {
    e.preventDefault();
    try {
      await onSet(workspace, name.trim());
      setDraft(null);
      setDone(true);
      setFailure(null);
    } catch (err) {
      setDone(false);
      setFailure(message(err));
    }
  }

  return (
    <form className="hatch-chat-replace hatch-chat-replace--row" onSubmit={(e) => void submit(e)}>
      <Text tone="muted" className="hatch-chat-filingemoji__state">
        {saved ? `:${saved}:` : 'Off'}
      </Text>
      <input
        type="text"
        autoComplete="off"
        spellCheck={false}
        placeholder="ticket"
        aria-label={`Filing emoji for ${workspace.name}`}
        value={name}
        onChange={(e) => {
          setDraft(e.target.value);
          setDone(false);
        }}
      />
      <Button type="submit" disabled={busy || name.trim() === saved}>
        Save
      </Button>
      <SettingNote dirty={dirty} saved={done} failure={failure} failureClassName="hatch-chat-replace__failure" />
    </form>
  );
}

/** Whether the workspace's app joins every public channel on its own. The tick is what is saved: it
    is sent at once, and a refusal's sentence is shown under it. */
export function JoinChannelsCell({
  workspace,
  busy,
  onSet,
}: {
  workspace: ChatWorkspace;
  busy: boolean;
  /** Rejects with the server's sentence when the change is refused. */
  onSet: (workspace: ChatWorkspace, on: boolean) => Promise<void>;
}) {
  const [done, setDone] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);

  async function toggle(on: boolean) {
    setDone(false);
    try {
      await onSet(workspace, on);
      setDone(true);
      setFailure(null);
    } catch (err) {
      setFailure(message(err));
    }
  }

  return (
    <div className="hatch-chat-joinchannels">
      <label className="hatch-chat-joinchannels__label">
        <input
          type="checkbox"
          checked={workspace.joinPublicChannels ?? false}
          disabled={busy}
          onChange={(e) => void toggle(e.target.checked)}
        />
        <span>Join every public channel</span>
        <SettingNote dirty={false} saved={done} />
      </label>
      <Text tone="muted" className="hatch-chat-joinchannels__note">
        Private channels still need /invite. An older app needs new events in its manifest, or a channel you remove it
        from is joined again.
      </Text>
      {failure && <p className="text-danger hatch-chat-joinchannels__failure">{failure}</p>}
    </div>
  );
}

/** The column a workspace's chat tickets are born in. The first choice is the column marked for
    filing, which is what a workspace with no choice gets. A done or a deferred column is not offered:
    the server refuses both. A choice is saved as soon as it is made. */
export function FilingColumnCell({
  workspace,
  statuses,
  busy,
  onSet,
}: {
  workspace: ChatWorkspace;
  statuses: Status[];
  busy: boolean;
  /** Rejects with the server's sentence when the column is refused. */
  onSet: (workspace: ChatWorkspace, statusId: number | null) => Promise<void>;
}) {
  const [done, setDone] = useState(false);
  const [failure, setFailure] = useState<string | null>(null);
  const choices = statuses.filter((s) => !s.isTerminal && !s.isDeferred).sort((a, b) => a.sortOrder - b.sortOrder);

  async function change(value: string) {
    setDone(false);
    try {
      await onSet(workspace, value === '' ? null : Number(value));
      setDone(true);
      setFailure(null);
    } catch (err) {
      setFailure(message(err));
    }
  }

  return (
    <div className="hatch-chat-replace hatch-chat-column">
      <div className="hatch-chat-column__row">
        <select
          aria-label={`Ticket column for ${workspace.name}`}
          value={workspace.filingStatusId ?? ''}
          disabled={busy}
          onChange={(e) => void change(e.target.value)}
        >
          <option value="">The column marked for filing</option>
          {choices.map((s) => (
            <option key={s.id} value={s.id}>
              {s.name}
            </option>
          ))}
        </select>
        <SettingNote dirty={false} saved={done} />
      </div>
      {failure && <p className="text-danger hatch-chat-replace__failure">{failure}</p>}
    </div>
  );
}

/** A workspace's app-level token: which of three states it is in, a box to
    paste or replace it, and Remove while one is held. Like the bot token it is
    typed into a password input, emptied before the answer, and never drawn
    back: no placeholder or hint here looks like a token. Removing asks nothing,
    since the token can be pasted again. */
export function AppTokenCell({
  workspace,
  busy,
  onSet,
  onRemove,
}: {
  workspace: ChatWorkspace;
  busy: boolean;
  /** Rejects with the service's sentence when the token is refused. */
  onSet: (workspace: ChatWorkspace, token: string) => Promise<void>;
  onRemove: (workspace: ChatWorkspace) => void;
}) {
  const [token, setToken] = useState('');
  const [failure, setFailure] = useState<string | null>(null);
  const held = workspace.hasAppToken || workspace.appTokenUnreadable;

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (token.trim() === '') return;
    const typed = token;
    setToken('');
    try {
      await onSet(workspace, typed);
      setFailure(null);
    } catch (err) {
      setFailure(message(err));
    }
  }

  return (
    <form className="hatch-chat-replace" onSubmit={(e) => void submit(e)}>
      {workspace.appTokenUnreadable ? (
        <p className="hatch-chat-apptoken__state text-danger">
          The app token cannot be read. Paste it again.
        </p>
      ) : workspace.hasAppToken ? (
        <p className="hatch-chat-apptoken__state">App token set</p>
      ) : (
        <Text tone="muted" className="hatch-chat-apptoken__state">
          No app token
        </Text>
      )}
      <input
        type="password"
        autoComplete="off"
        spellCheck={false}
        placeholder="App-level token"
        aria-label={`App-level token for ${workspace.name}`}
        value={token}
        onChange={(e) => setToken(e.target.value)}
      />
      <Button type="submit" disabled={busy || token.trim() === ''}>
        {workspace.hasAppToken ? 'Replace app token' : 'Set app token'}
      </Button>
      {held && (
        <Button type="button" disabled={busy} onClick={() => onRemove(workspace)}>
          Remove app token
        </Button>
      )}
      {failure && <p className="text-danger hatch-chat-replace__failure">{failure}</p>}
    </form>
  );
}

/** The question Remove waits on. Only its confirm button deletes. */
export function RemoveDialog({
  workspace,
  busy,
  onClose,
  onConfirm,
}: {
  workspace: ChatWorkspace | null;
  busy: boolean;
  onClose: () => void;
  onConfirm: (workspace: ChatWorkspace) => void;
}) {
  return (
    <Modal open={workspace !== null} onClose={onClose} title={`Remove ${workspace?.name ?? ''}?`}>
      {workspace && (
        <div className="hatch-claim-clear">
          <p>
            This disconnects {workspace.name} and removes its token and everything Hatch holds for it. Nothing in the
            workspace itself is touched, and it can be connected again with a token.
          </p>
          <div className="hatch-form-actions">
            <Button onClick={onClose}>Leave it</Button>
            <Button variant="danger" loading={busy} onClick={() => onConfirm(workspace)}>
              Remove
            </Button>
          </div>
        </div>
      )}
    </Modal>
  );
}
