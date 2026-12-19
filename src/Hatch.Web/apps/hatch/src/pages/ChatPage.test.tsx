import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { Children, type ReactElement, type ReactNode } from 'react';
import { AddTokenForm, AppTokenCell, DeliveryState, FilingColumnCell, FilingEmojiCell, JoinChannelsCell, LinksOffNote, ListenState, ManifestBlock, ManifestChangesView, ManifestMergeView, RemoveDialog, ReplaceTokenForm, TypeEmojiCell, TypeEmojiHint, WorkspaceCard, deliveryIsQuiet, draftIsDirty } from './ChatPage';
import { mergeSlackManifest } from '../lib/slackManifest';
import type { ChatWorkspace, ChatWorkspaceDelivery, Project, Status } from '../types';

// The client reaches lib/clientLogger, which reads `window` at import, and
// there is no jsdom here.
vi.mock('../lib/clientLogger', () => ({ clientLogger: { error: () => {} } }));

const NOW = new Date('2026-03-01T12:00:00Z');

const workspace = (id: number, name: string, hasToken = true): ChatWorkspace => ({
  id,
  provider: 'slack',
  externalId: `T${id}`,
  name,
  hasToken,
  hasAppToken: false,
  appTokenUnreadable: false,
  createdAt: '2026-03-01T11:00:00Z',
  projectIds: [],
});

const project = (id: number, key: string, name: string): Project => ({ id, key, name }) as Project;
const PROJECTS = [project(1, 'AER', 'Aerie'), project(2, 'BEE', 'Hive')];

const FELLOWSHIP = workspace(1, 'Fellowship');
const noop = () => {};

const status = (id: number, name: string, sortOrder: number, over: Partial<Status> = {}): Status =>
  ({ id, name, sortOrder, isTerminal: false, isDeferred: false, ...over }) as Status;
// Out of order on purpose: the choice is read in column order.
const STATUSES = [
  status(3, 'Doing', 2),
  status(1, 'Backlog', 0),
  status(2, 'Ready', 1),
  status(4, 'Shipped', 3, { isTerminal: true }),
  status(5, 'Parked', 4, { isDeferred: true }),
];

/** One workspace's card, drawn alone. */
const card = (w: ChatWorkspace, busy = false, delivery?: ChatWorkspaceDelivery) =>
  renderToStaticMarkup(
    <WorkspaceCard
      workspace={w}
      projects={PROJECTS}
      delivery={delivery}
      now={NOW}
      busy={busy}
      onBound={noop}
      onReplace={async () => {}}
      onSetAppToken={async () => {}}
      onRemoveAppToken={noop}
      onSetTypeEmoji={async () => {}}
      statuses={STATUSES}
      onSetFilingColumn={async () => {}}
      onSetFilingEmoji={async () => {}}
      onSetJoinPublicChannels={async () => {}}
      onRemove={noop}
    />,
  );

/** The card's group titles, in the order drawn. */
const groups = (html: string) => [...html.matchAll(/<h3 class="hatch-chat-group__title">([^<]*)<\/h3>/g)].map((m) => m[1]);
/** The text of a group: from its title to the next one, or the foot. */
const group = (html: string, title: string) => {
  const from = html.indexOf(`>${title}</h3>`);
  const rest = html.slice(from + 1);
  const next = rest.search(/hatch-chat-group__title|hatch-chat-workspace__foot/);
  return rest.slice(0, next);
};

const withAppToken = (over: Partial<ChatWorkspace>): ChatWorkspace => ({ ...workspace(1, 'Fellowship'), ...over });
const cell = (w: ChatWorkspace, busy = false) =>
  renderToStaticMarkup(<AppTokenCell workspace={w} busy={busy} onSet={async () => {}} onRemove={noop} />);

const typeEmoji = (w: ChatWorkspace, busy = false) =>
  renderToStaticMarkup(<TypeEmojiCell workspace={w} busy={busy} onSet={async () => {}} />);

describe('the draft rule', () => {
  it('is dirty only once the box was typed in and its trimmed text differs', () => {
    expect(draftIsDirty(null, 'ticket')).toBe(false);
    expect(draftIsDirty('ticket', 'ticket')).toBe(false);
    expect(draftIsDirty(' ticket ', 'ticket')).toBe(false);
    expect(draftIsDirty('', 'ticket')).toBe(true);
    expect(draftIsDirty('bug', '')).toBe(true);
  });
});

describe('what the settings say at rest', () => {
  it('draws neither Saved nor Not saved on any of the four cells', () => {
    const w = { ...FELLOWSHIP, typeEmoji: 'issue-{type}', filingEmoji: 'ticket' };
    for (const html of [typeEmoji(w), filingEmoji(w), filingColumn(w), joinChannels(w)]) {
      expect(html).not.toContain('Saved');
      expect(html).not.toContain('Not saved');
    }
  });

  it('puts Save after the box in the same form on both emoji cells, which carry the row class', () => {
    for (const html of [typeEmoji(FELLOWSHIP), filingEmoji(FELLOWSHIP)]) {
      const form = html.slice(html.indexOf('<form'), html.indexOf('</form>'));
      expect(form).toContain('hatch-chat-replace--row');
      expect(form.indexOf('<input')).toBeGreaterThan(-1);
      expect(form.indexOf('>Save<')).toBeGreaterThan(form.indexOf('<input'));
    }
  });
});

describe('the type emoji cell', () => {
  it('says the standard emoji and the type are used where no pattern is set, with an issue-{type} hint', () => {
    const hint = renderToStaticMarkup(<TypeEmojiHint saved="" />);
    expect(hint).toContain('Standard emoji, with the type');
    expect(hint).not.toContain('files a');
    const html = typeEmoji(FELLOWSHIP);
    expect(html).toContain('placeholder="issue-{type}"');
    expect(html).toContain('aria-label="Type emoji for Fellowship"');
  });

  it('shows the saved pattern, and how a task reads with it', () => {
    expect(typeEmoji({ ...FELLOWSHIP, typeEmoji: 'issue-{type}' })).toContain('value="issue-{type}"');
    const hint = renderToStaticMarkup(<TypeEmojiHint saved="issue-{type}" />);
    expect(hint).toContain('Posts read shipped :issue-task:');
    expect(hint).toContain('Reacting with :issue-bug: files a bug');
  });

  it('keeps Save off until the box differs from what is saved', () => {
    expect(typeEmoji({ ...FELLOWSHIP, typeEmoji: 'issue-{type}' })).toMatch(/<button[^>]*disabled[^>]*>Save<\/button>/);
  });

  it('is under Type emoji in the Messages group of the card, its state as the hint', () => {
    const html = group(card(FELLOWSHIP), 'Messages');
    expect(html).toContain('Type emoji</span>');
    expect(html).toContain('aria-label="Type emoji for Fellowship"');
    expect(html).toContain('<span class="hatch-field__hint"><span class="hatch-chat-typeemoji__state">Standard emoji, with the type');
  });
});

const filingColumn = (w: ChatWorkspace, busy = false) =>
  renderToStaticMarkup(<FilingColumnCell workspace={w} statuses={STATUSES} busy={busy} onSet={async () => {}} />);

describe('the ticket column cell', () => {
  it('offers the column marked for filing first, and chooses it where nothing is saved', () => {
    const html = filingColumn(FELLOWSHIP);
    expect(html).toContain('aria-label="Ticket column for Fellowship"');
    expect(html).toMatch(/<option value="" selected="">The column marked for filing<\/option>/);
  });

  it('lists the columns in order, and leaves out a done and a deferred one', () => {
    const html = filingColumn(FELLOWSHIP);
    expect(html.indexOf('Backlog')).toBeLessThan(html.indexOf('Ready'));
    expect(html.indexOf('Ready')).toBeLessThan(html.indexOf('Doing'));
    expect(html).not.toContain('Shipped');
    expect(html).not.toContain('Parked');
  });

  it('selects the saved column', () => {
    expect(filingColumn({ ...FELLOWSHIP, filingStatusId: 2 })).toMatch(/<option value="2" selected="">Ready<\/option>/);
  });
});

const filingEmoji = (w: ChatWorkspace, busy = false) =>
  renderToStaticMarkup(<FilingEmojiCell workspace={w} busy={busy} onSet={async () => {}} />);

describe('the filing emoji cell', () => {
  it('says Off while no emoji is set, with a ticket hint', () => {
    const html = filingEmoji(FELLOWSHIP);
    expect(html).toContain('>Off<');
    expect(html).toContain('placeholder="ticket"');
    expect(html).toContain('aria-label="Filing emoji for Fellowship"');
  });

  it('shows the saved name as its value', () => {
    const html = filingEmoji({ ...FELLOWSHIP, filingEmoji: 'ticket' });
    expect(html).toContain('value="ticket"');
    expect(html).toContain('>:ticket:<');
    expect(html).not.toContain('files a ticket');
  });

  it('keeps Save off until the box differs from what is saved', () => {
    expect(filingEmoji({ ...FELLOWSHIP, filingEmoji: 'ticket' })).toMatch(/<button[^>]*disabled[^>]*>Save<\/button>/);
  });

  it('is drawn in the Filing group of the card, with its hint', () => {
    const html = group(card(FELLOWSHIP), 'Filing');
    expect(html).toContain('Filing emoji</span>');
    expect(html).toContain('aria-label="Filing emoji for Fellowship"');
    expect(html).toContain('Reacting with it on a message files a ticket');
    expect(html).toContain('Ticket column</span>');
    expect(html).toContain('aria-label="Ticket column for Fellowship"');
    expect(html).toContain('Where a ticket filed from chat starts');
    expect(html).toContain('>Off<');
  });

  it('reads :ticket: in the card once an emoji is saved', () => {
    expect(group(card({ ...FELLOWSHIP, filingEmoji: 'ticket' }), 'Filing')).toContain('>:ticket:<');
  });
});

const joinChannels = (w: ChatWorkspace, busy = false) =>
  renderToStaticMarkup(<JoinChannelsCell workspace={w} busy={busy} onSet={async () => {}} />);

describe('the public channels cell', () => {
  it('is a labelled tick, off until the workspace asks', () => {
    const html = joinChannels(FELLOWSHIP);
    expect(html).toContain('<span>Join every public channel</span>');
    expect(html).toContain('type="checkbox"');
    expect(html).not.toContain('checked');
    expect(html).not.toContain('disabled');
  });

  it('is ticked where the workspace asks, and off while a write is in flight', () => {
    expect(joinChannels({ ...FELLOWSHIP, joinPublicChannels: true })).toContain('checked=""');
    expect(joinChannels(FELLOWSHIP, true)).toContain('disabled=""');
  });

  it('says what it does not reach', () => {
    const html = joinChannels(FELLOWSHIP);
    expect(html).toContain('Private channels still need /invite.');
    expect(html).toContain('An older app needs new events in its manifest');
  });

  it('is drawn in the Filing group of the card', () => {
    expect(group(card(FELLOWSHIP), 'Filing')).toContain('Join every public channel');
  });
});

describe('the workspace card', () => {
  it('is headed by the workspace name, and is a section named for it', () => {
    const html = card(FELLOWSHIP);
    expect(html).toContain('<section class="hatch-chat-workspace" aria-label="Fellowship">');
    expect(html).toMatch(/<h2 class="hatch-section-title hatch-chat-workspace__name">Fellowship<\/h2>/);
    expect(html).not.toContain('<table');
    expect(html).not.toContain('<th>');
    expect(html).not.toContain('Emoji, channels and ticket column');
  });

  it('has one headed group each for Connection, Messages, Filing and Projects, in that order', () => {
    expect(groups(card(FELLOWSHIP))).toEqual(['Connection', 'Messages', 'Filing', 'Projects']);
  });

  it('puts Remove at the foot, after the groups', () => {
    const html = card(FELLOWSHIP);
    const foot = html.indexOf('hatch-chat-workspace__foot');
    expect(foot).toBeGreaterThan(html.indexOf('>Projects</h3>'));
    expect(html.slice(foot)).toContain('>Remove<');
    expect(html.match(/>Remove</g)).toHaveLength(1);
  });

  it('shows Token set with a Replace token form under the Bot token label, and when it was connected', () => {
    const html = group(card(FELLOWSHIP), 'Connection');
    expect(html).toContain('Bot token</span>');
    expect(html).toContain('Token set');
    expect(html).toContain('Hatch never shows it again');
    expect(html).toContain('Replace token');
    expect(html).toContain('Connected</span>');
    expect(html).toContain('1 hour ago');
  });

  it('says no token where the server holds none', () => {
    expect(group(card(workspace(3, 'Bare', false)), 'Connection')).toContain('No token');
  });

  it('never draws anything token-shaped', () => {
    const html = card(FELLOWSHIP);
    expect(html).not.toMatch(/xoxb-/);
    expect(html).not.toMatch(/xox[a-z]-/);
  });

  it('gives each workspace its own card, named for it', () => {
    const html = [FELLOWSHIP, workspace(2, 'Youth')].map((w) => card(w));
    expect(html[0]).toContain('aria-label="Fellowship"');
    expect(html[0]).not.toContain('Youth');
    expect(html[1]).toContain('aria-label="New token for Youth"');
    expect(html[1]).not.toContain('Fellowship');
  });

  it('lists every project to bind in its Projects group, ticked where bound', () => {
    const html = card({ ...FELLOWSHIP, projectIds: [2] });
    const projects = group(html, 'Projects');
    expect(projects).toContain('aria-label="Projects bound to Fellowship"');
    expect(projects).toContain('Aerie');
    expect(projects).toContain('Hive');
    // The two projects, and the public channels tick.
    expect(html.match(/type="checkbox"/g)).toHaveLength(3);
    expect(html.match(/checked=""/g)).toHaveLength(1);
  });

  it('gives every setting a label, and a hint that stays out of the control name', () => {
    const html = card(FELLOWSHIP);
    for (const label of ['Bot token', 'App token', 'Connected', 'Type emoji', 'Sending', 'Filing emoji', 'Ticket column']) {
      expect(html).toContain(`<span class="hatch-field__label">${label}</span>`);
    }
    expect(html).not.toContain('<label class="hatch-field__control">');
    for (const hint of [
      'Hatch never shows it again',
      'Messages waiting, dropped, and what Slack last said',
      'Reacting with it on a message files a ticket',
      'Where a ticket filed from chat starts',
    ]) {
      expect(html).toContain(hint);
    }
  });

  it('disables the controls while a write is in flight', () => {
    expect(card(FELLOWSHIP, true).match(/disabled=""/g)?.length).toBeGreaterThanOrEqual(2);
  });
});

describe('the app token cell', () => {
  const SET = withAppToken({ hasAppToken: true });
  const UNREADABLE = withAppToken({ hasAppToken: true, appTokenUnreadable: true });

  it('is under App token in the Connection group of the card', () => {
    const html = group(card(SET), 'Connection');
    expect(html).toContain('App token</span>');
    expect(html).toContain('aria-label="App-level token for Fellowship"');
    expect(html).toContain('Lets Hatch hear button presses in Slack');
  });

  it('says App token set where one is held', () => {
    const html = cell(SET);
    expect(html).toContain('App token set');
    expect(html).not.toContain('No app token');
  });

  it('says No app token where none is held', () => {
    const html = cell(withAppToken({}));
    expect(html).toContain('No app token');
    expect(html).not.toContain('App token set');
  });

  it('says the token cannot be read, and to paste it again, when it is unreadable', () => {
    const html = cell(UNREADABLE);
    expect(html).toContain('cannot be read');
    expect(html).toContain('Paste it again');
    expect(html).toContain('text-danger');
    expect(html).not.toContain('App token set');
  });

  it('offers Set app token where none is held and Replace app token where one is', () => {
    expect(cell(withAppToken({}))).toContain('Set app token');
    expect(cell(withAppToken({}))).not.toContain('Replace app token');
    expect(cell(SET)).toContain('Replace app token');
    expect(cell(SET)).not.toContain('Set app token');
  });

  it('offers Remove app token only where a token is set or unreadable', () => {
    expect(cell(withAppToken({}))).not.toContain('Remove app token');
    expect(cell(SET)).toContain('Remove app token');
    expect(cell(withAppToken({ appTokenUnreadable: true }))).toContain('Remove app token');
  });

  it('is a password box with autocomplete off, named for its workspace', () => {
    const html = cell(SET);
    expect(html).toContain('type="password"');
    expect(html).toContain('autoComplete="off"');
    expect(html).toContain('aria-label="App-level token for Fellowship"');
    expect(html).not.toMatch(/value="xapp/);
  });

  it('never draws anything shaped like an app-level token', () => {
    for (const w of [withAppToken({}), SET, UNREADABLE]) expect(cell(w)).not.toContain('xapp-');
    expect(card(SET)).not.toContain('xapp-');
    expect(card(UNREADABLE)).not.toContain('xapp-');
  });

  it('disables its buttons while a write is in flight, and the Set button while the box is blank', () => {
    expect(cell(SET).match(/disabled=""/g)).toHaveLength(1);
    expect(cell(SET, true).match(/disabled=""/g)).toHaveLength(2);
    expect(cell(withAppToken({}), true).match(/disabled=""/g)).toHaveLength(1);
  });
});

const delivery = (over: Partial<ChatWorkspaceDelivery> = {}): ChatWorkspaceDelivery => ({
  workspaceId: 1,
  waiting: 0,
  dropped: 0,
  lastSaid: null,
  lastSaidAt: null,
  failingSince: null,
  listeningSince: null,
  listenFailingSince: null,
  listenLastSaid: null,
  ...over,
});

describe('what is waiting to be sent', () => {
  const state = (over: Partial<ChatWorkspaceDelivery>) =>
    renderToStaticMarkup(<DeliveryState state={delivery(over)} now={NOW} />);

  it('shows how many wait, how many were dropped, and what Slack last said with its time', () => {
    const html = state({ waiting: 2, dropped: 1, lastSaid: 'ratelimited', lastSaidAt: '2026-03-01T11:57:00Z' });
    expect(html).toContain('2 waiting');
    expect(html).toContain('1 dropped');
    expect(html).toContain('Slack said: ratelimited');
    expect(html).toContain('3 minutes ago');
  });

  it('draws nothing for a workspace with none of the three', () => {
    expect(state({})).toBe('');
    expect(renderToStaticMarkup(<DeliveryState state={undefined} now={NOW} />)).toBe('');
  });

  it('leaves out the numbers that are zero', () => {
    const html = state({ waiting: 3 });
    expect(html).toContain('3 waiting');
    expect(html).not.toContain('dropped');
    expect(html).not.toContain('Slack said');
  });

  it('is under Sending in the Messages group of the card', () => {
    const html = group(card(FELLOWSHIP, false, delivery({ waiting: 4 })), 'Messages');
    expect(html).toContain('Sending</span>');
    expect(html).toContain('4 waiting');
    expect(html).not.toContain('Nothing waiting');
  });

  it('says Nothing waiting where it would draw nothing, with and without an entry', () => {
    expect(group(card(FELLOWSHIP), 'Messages')).toContain('Nothing waiting');
    expect(group(card(FELLOWSHIP, false, delivery({})), 'Messages')).toContain('Nothing waiting');
    expect(deliveryIsQuiet(undefined)).toBe(true);
    expect(deliveryIsQuiet(delivery({}))).toBe(true);
    expect(deliveryIsQuiet(delivery({ lastSaid: '  ' }))).toBe(true);
    expect(deliveryIsQuiet(delivery({ dropped: 1 }))).toBe(false);
    expect(deliveryIsQuiet(delivery({ lastSaid: 'ratelimited' }))).toBe(false);
  });

  it('says messages carry no link, and names HATCH_PUBLIC_URL', () => {
    const html = renderToStaticMarkup(<LinksOffNote />);
    expect(html).toContain('no link');
    expect(html).toContain('HATCH_PUBLIC_URL');
  });
});

describe('whether Hatch is listening', () => {
  const HELD = withAppToken({ hasAppToken: true });
  const UNREADABLE = withAppToken({ hasAppToken: true, appTokenUnreadable: true });
  const listen = (w: ChatWorkspace, over?: Partial<ChatWorkspaceDelivery>) =>
    renderToStaticMarkup(<ListenState workspace={w} state={over ? delivery(over) : undefined} now={NOW} />);

  it('draws nothing where no app token is held', () => {
    expect(listen(withAppToken({}))).toBe('');
    expect(listen(withAppToken({}), { listeningSince: '2026-03-01T11:00:00Z' })).toBe('');
  });

  it('says Listening, and when the connection opened', () => {
    const html = listen(HELD, { listeningSince: '2026-03-01T11:57:00Z' });
    expect(html).toContain('Listening');
    expect(html).toContain('opened 3 minutes ago');
    expect(html).not.toContain('Not listening');
    expect(html).not.toContain('text-danger');
  });

  it('says Not listening in red, with when it first failed and what Slack said', () => {
    const html = listen(HELD, {
      listeningSince: '2026-03-01T08:00:00Z',
      listenFailingSince: '2026-03-01T11:55:00Z',
      listenLastSaid: 'invalid_auth',
    });
    expect(html).toContain('text-danger');
    expect(html).toContain('Not listening');
    expect(html).not.toContain('Not listening yet');
    expect(html).toContain('first failed 5 minutes ago');
    expect(html).toContain('Slack said: invalid_auth');
    expect(html).not.toContain('opened');
  });

  it('says Not listening yet, not in red, for a held token that has neither opened nor failed', () => {
    const html = listen(HELD, {});
    expect(html).toContain('Not listening yet');
    expect(html).not.toContain('text-danger');
    expect(html).not.toContain('Slack said');
  });

  it('reads Not listening for an unreadable token with a stale open time, and does not give Slack the words', () => {
    const html = listen(UNREADABLE, {
      listeningSince: '2026-03-01T08:00:00Z',
      listenLastSaid: 'The app token cannot be read.',
    });
    expect(html).toContain('Not listening');
    expect(html).toContain('text-danger');
    expect(html).not.toContain('Listening<');
    expect(html).not.toContain('Slack said');
  });

  it('reads Not listening yet for a held token with no delivery entry', () => {
    const html = listen(HELD);
    expect(html).toContain('Not listening yet');
  });

  it('is drawn under Listening in the Connection group of the card', () => {
    const html = group(card(HELD, false, delivery({ listeningSince: '2026-03-01T11:57:00Z' })), 'Connection');
    expect(html).toContain('Listening</span>');
    expect(html).toContain('hatch-chat-listen');
    expect(html).toContain('opened 3 minutes ago');
  });

  it('is left off the card where no app token is held', () => {
    const html = card(withAppToken({}), false, delivery({ listeningSince: '2026-03-01T11:57:00Z' }));
    expect(html).not.toContain('hatch-chat-listen');
    expect(html).not.toContain('<span class="hatch-field__label">Listening</span>');
  });

  it('is drawn for an unreadable token too', () => {
    expect(card(UNREADABLE)).toContain('<span class="hatch-field__label">Listening</span>');
  });
});

describe('the replace token input', () => {
  it('is a password input that names the workspace, and starts empty', () => {
    const html = renderToStaticMarkup(<ReplaceTokenForm workspace={FELLOWSHIP} busy={false} onReplace={async () => {}} />);
    expect(html).toContain('type="password"');
    expect(html).toContain('autoComplete="off"');
    expect(html).toContain('aria-label="New token for Fellowship"');
    expect(html).not.toContain('value="xoxb');
  });
});

describe('the remove dialog', () => {
  it('draws nothing while nothing waits', () => {
    const html = renderToStaticMarkup(<RemoveDialog workspace={null} busy={false} onClose={noop} onConfirm={noop} />);
    expect(html).not.toContain('Remove');
  });

  it('names the workspace and carries the confirm and a way out', () => {
    const html = renderToStaticMarkup(<RemoveDialog workspace={FELLOWSHIP} busy={false} onClose={noop} onConfirm={noop} />);
    expect(html).toContain('Remove Fellowship?');
    expect(html).toContain('Leave it');
    expect(html).toContain('>Remove<');
  });
});

describe('the add form', () => {
  const form = (failure: string | null, token = '') =>
    renderToStaticMarkup(<AddTokenForm token={token} busy={false} failure={failure} onToken={noop} onSubmit={noop} />);

  it('takes the token in a password input with autocomplete off', () => {
    const html = form(null);
    expect(html).toContain('type="password"');
    expect(html).toContain('autoComplete="off"');
    expect(html).toContain('Connect');
  });

  it('shows the server sentence under the input when a token is refused', () => {
    const html = form('invalid_auth');
    expect(html).toContain('<p class="text-danger">invalid_auth</p>');
  });

  it('shows no failure line otherwise', () => {
    expect(form(null)).not.toContain('text-danger');
  });

  it('leaves Connect disabled until something is typed', () => {
    const button = (html: string) => html.match(/<button[^>]*>/)![0];
    expect(button(form(null))).toContain('disabled=""');
    expect(button(form(null, 'xoxb-a.b.c'))).not.toContain('disabled');
  });
});

describe('the manifest block', () => {
  it('puts the manifest text in a pre, and says where it goes', () => {
    const html = renderToStaticMarkup(<ManifestBlock manifest={'{"display_information":{"name":"Hatch"}}'} />);
    expect(html).toMatch(/<pre[^>]*class="hatch-chat-manifest"[^>]*>/);
    expect(html).toContain('&quot;display_information&quot;');
    expect(html).toContain('create an app from a manifest');
  });

  it('says it is reading while the manifest has not come', () => {
    const html = renderToStaticMarkup(<ManifestBlock manifest={null} />);
    expect(html).toContain('Reading the manifest');
    expect(html).not.toContain('<pre');
  });
});

describe('what is new in the manifest', () => {
  const block = (workspaces: ChatWorkspace[]) =>
    renderToStaticMarkup(<ManifestBlock manifest="{}" workspaces={workspaces} />);
  const view = (over: Partial<Parameters<typeof ManifestChangesView>[0]>) =>
    renderToStaticMarkup(<ManifestChangesView name="Fellowship" additions={null} failure={null} {...over} />);

  it('is offered once a workspace is connected, and not before', () => {
    expect(block([FELLOWSHIP])).toContain('What&#x27;s new in the manifest');
    expect(block([])).not.toContain('What&#x27;s new in the manifest');
  });

  it('copies under a label that says the manifest is for a new app', () => {
    vi.stubGlobal('navigator', { clipboard: { writeText: async () => {} } });
    try {
      expect(block([])).toContain('Copy manifest for a new app');
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('heads each block of lines with its place, under the workspace name, with what to do', () => {
    const html = view({ additions: [{ path: 'oauth_config.scopes.bot', lines: '"commands"' }] });
    expect(html).toMatch(/<h3[^>]*>Fellowship<\/h3>/);
    expect(html).toMatch(/<h4[^>]*>oauth_config\.scopes\.bot<\/h4>/);
    expect(html).toMatch(/<pre[^>]*>&quot;commands&quot;<\/pre>/);
    expect(html).toContain('Change nothing else, then install the app again.');
  });

  it('says there is nothing to add where the app lacks nothing', () => {
    const html = view({ additions: [] });
    expect(html).toContain('There is nothing to add.');
    expect(html).not.toContain('<pre');
    expect(html).not.toContain('Change nothing else');
  });

  it('says why where Slack could not be asked', () => {
    const html = view({ failure: 'Slack could not be reached; try again' });
    expect(html).toContain('<p class="text-danger">Slack could not be reached; try again</p>');
    expect(html).not.toContain('<pre');
  });

  it('says it is asking while the answer has not come', () => {
    expect(view({})).toContain('Asking what the app has');
  });

  it('shows the box after the lines, in every state', () => {
    const html = renderToStaticMarkup(
      <ManifestChangesView name="Fellowship" additions={[]} failure={null}>
        <div className="hatch-chat-merge">the box</div>
      </ManifestChangesView>,
    );
    expect(html.indexOf('There is nothing to add.')).toBeLessThan(html.indexOf('the box'));
  });
});

describe('merging a pasted manifest', () => {
  const VALID = '{"display_information":{"name":"Quacker"},"settings":{"event_subscriptions":{"bot_events":[]}}}';
  const HATCHS = '{"display_information":{"name":"Hatch"},"settings":{"event_subscriptions":{"bot_events":["app_mention"]}}}';

  it('shows the merged manifest, its label, and the copy button, with a list of what changed', () => {
    vi.stubGlobal('navigator', { clipboard: { writeText: async () => {} } });
    try {
      const outcome = mergeSlackManifest(VALID, HATCHS);
      const html = renderToStaticMarkup(<ManifestMergeView name="Fellowship" outcome={outcome} />);
      expect(html).toMatch(/<pre[^>]*aria-label="Merged manifest for Fellowship"[^>]*>/);
      expect(html).toContain('Copy merged manifest');
      expect(html).toMatch(/<code>settings\.event_subscriptions\.bot_events<\/code>/);
      expect(html).toContain('added');
    } finally {
      vi.unstubAllGlobals();
    }
  });

  it('gives each row its own key where several items are added to one list', () => {
    const pasted = '{"display_information":{"name":"Quacker"},"oauth_config":{"scopes":{"bot":[]}}}';
    const hatchs = '{"display_information":{"name":"Hatch"},"oauth_config":{"scopes":{"bot":["chat:write","im:history"]}}}';
    const outcome = mergeSlackManifest(pasted, hatchs);
    expect(outcome.status).toBe('merged');
    if (outcome.status !== 'merged') return;
    expect(outcome.changes.filter((c) => c.path === 'oauth_config.scopes.bot')).toHaveLength(2);

    vi.stubGlobal('navigator', { clipboard: { writeText: async () => {} } });
    const error = vi.spyOn(console, 'error').mockImplementation(() => {});
    try {
      const html = renderToStaticMarkup(<ManifestMergeView name="Fellowship" outcome={outcome} />);
      expect(html.match(/<li>/g)).toHaveLength(2);
      expect(error).not.toHaveBeenCalled();
    } finally {
      error.mockRestore();
      vi.unstubAllGlobals();
    }

    // The server renderer does not warn about a repeated key; only the client
    // reconciler does, and no test here renders on the client. So read the keys
    // off the element tree itself. The view has no hooks, so calling it is legal.
    const tree = ManifestMergeView({ name: 'Fellowship', outcome }) as ReactElement<{ children: ReactNode }>;
    const children = Children.toArray(tree.props.children) as ReactElement<{ children: ReactNode }>[];
    const list = children.find((child) => child.type === 'ul');
    expect(list).toBeDefined();
    const keys = (list!.props.children as ReactElement[]).map((li) => li.key);
    expect(keys).toHaveLength(2);
    expect(new Set(keys).size).toBe(keys.length);
  });

  it('shows a switched change where Hatch\'s own value must win', () => {
    const outcome = mergeSlackManifest(
      '{"display_information":{"name":"Quacker"},"settings":{"socket_mode_enabled":false}}',
      '{"display_information":{"name":"Hatch"},"settings":{"socket_mode_enabled":true}}',
    );
    const html = renderToStaticMarkup(<ManifestMergeView name="Fellowship" outcome={outcome} />);
    expect(html).toContain('switched');
  });

  it('says there is nothing to add, and shows no merged manifest, where nothing is missing', () => {
    const outcome = mergeSlackManifest(HATCHS, HATCHS);
    const html = renderToStaticMarkup(<ManifestMergeView name="Fellowship" outcome={outcome} />);
    expect(html).toContain('This manifest has everything Hatch needs. There is nothing to add.');
    expect(html).not.toContain('<pre');
    expect(html).not.toContain('Copy merged manifest');
  });

  it('shows the function\'s own refusal where the pasted text is not JSON', () => {
    const outcome = mergeSlackManifest('nope', '{}');
    const html = renderToStaticMarkup(<ManifestMergeView name="Fellowship" outcome={outcome} />);
    expect(html).toContain('That is not JSON');
    expect(html).not.toContain('<pre');
  });

  it('shows the refusal where the pasted text is JSON but not a manifest', () => {
    const outcome = mergeSlackManifest('{}', '{}');
    const html = renderToStaticMarkup(<ManifestMergeView name="Fellowship" outcome={outcome} />);
    expect(html).toContain('That is JSON, but not a Slack app manifest.');
  });

  it("shows the refusal where Hatch's own manifest has not loaded", () => {
    const outcome = mergeSlackManifest(VALID, '');
    const html = renderToStaticMarkup(<ManifestMergeView name="Fellowship" outcome={outcome} />);
    expect(html).toContain('own manifest has not loaded, so there is nothing to merge with.');
  });
});
