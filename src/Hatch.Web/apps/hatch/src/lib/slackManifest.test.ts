import { describe, expect, it } from 'vitest';
import {
  mergeSlackManifest,
  NO_HATCH_MANIFEST_WORDS,
  NOT_A_MANIFEST_WORDS,
  NOT_JSON_WORDS,
  type ManifestMerge,
} from './slackManifest';

const SCOPES = [
  'chat:write',
  'channels:read',
  'groups:read',
  'users:read',
  'users:read.email',
  'im:write',
  'files:write',
  'reactions:write',
  'app_mentions:read',
  'channels:history',
  'groups:history',
  'channels:join',
  'chat:write.public',
  'im:history',
  'im:read',
  'mpim:history',
  'mpim:read',
  'mpim:write',
  'files:read',
  'reactions:read',
  'emoji:read',
  'chat:write.customize',
  'links:read',
  'links:write',
  'commands',
  'usergroups:read',
];

const OLD_EVENTS = [
  'app_mention',
  'message.channels',
  'message.groups',
  'message.im',
  'message.mpim',
  'reaction_added',
  'member_joined_channel',
];

const NEW_EVENTS = ['channel_created', 'channel_unarchive', 'channel_left', 'member_left_channel', 'link_shared'];

const HATCHS_COMMAND = {
  command: '/hatch',
  description: 'File a ticket, or show one',
  usage_hint: 'a request, or a ticket key',
  should_escape: false,
};

/** What SlackChatProvider.BuildManifest writes, with a domain set. */
const HATCHS = JSON.stringify(
  {
    display_information: { name: 'Quacker' },
    features: {
      bot_user: { display_name: 'Quacker' },
      app_home: { messages_tab_enabled: true, messages_tab_read_only_enabled: false },
      slash_commands: [HATCHS_COMMAND],
      unfurl_domains: ['hatch.example'],
    },
    oauth_config: { scopes: { bot: SCOPES } },
    settings: {
      socket_mode_enabled: true,
      interactivity: { is_enabled: true },
      event_subscriptions: { bot_events: [...OLD_EVENTS, ...NEW_EVENTS] },
      org_deploy_enabled: false,
      token_rotation_enabled: false,
    },
  },
  null,
  2,
);

/** The parts of a manifest the cases below edit. */
interface Manifest {
  display_information: Record<string, unknown>;
  features: Record<string, unknown> & {
    bot_user: Record<string, unknown>;
    app_home?: Record<string, unknown>;
    slash_commands?: unknown;
    unfurl_domains?: unknown;
  };
  oauth_config: { scopes: { bot: string[] } };
  settings: Record<string, unknown> & { event_subscriptions: { bot_events: unknown } };
}

/** Hatch's manifest with `edit` applied, as the text somebody would paste. */
function pasted(edit: (manifest: Manifest) => void): string {
  const manifest: Manifest = JSON.parse(HATCHS);
  edit(manifest);
  return JSON.stringify(manifest);
}

function merged(text: string): Extract<ManifestMerge, { status: 'merged' }> & { manifest: Manifest } {
  const result = mergeSlackManifest(text, HATCHS);
  if (result.status !== 'merged') throw new Error(`expected a merge, got ${result.status}`);
  return { ...result, manifest: JSON.parse(result.text) };
}

const older = pasted((m) => {
  m.display_information.description = 'Tickets from chat';
  m.display_information.long_description = 'Files and shows tickets.';
  m.display_information.background_color = '#1d1d1d';
  m.features.bot_user.always_online = true;
  delete m.features.unfurl_domains;
  m.settings.event_subscriptions.bot_events = OLD_EVENTS;
});

describe('mergeSlackManifest', () => {
  it("adds an older app's missing events and domain, and keeps what only it has", () => {
    const { manifest, changes } = merged(older);
    expect(manifest.display_information).toEqual({
      name: 'Quacker',
      description: 'Tickets from chat',
      long_description: 'Files and shows tickets.',
      background_color: '#1d1d1d',
    });
    expect(manifest.features.bot_user.always_online).toBe(true);
    expect(manifest.settings.event_subscriptions.bot_events).toEqual([...OLD_EVENTS, ...NEW_EVENTS]);
    expect(manifest.features.unfurl_domains).toEqual(['hatch.example']);
    expect(changes).toEqual([
      { path: 'features.unfurl_domains', value: ['hatch.example'], kind: 'added' },
      ...NEW_EVENTS.map((value) => ({ path: 'settings.event_subscriptions.bot_events', value, kind: 'added' })),
    ]);
  });

  it('writes the merged text with two spaces', () => {
    const { text } = merged(older);
    expect(text).toBe(JSON.stringify(JSON.parse(text), null, 2));
  });

  it("finds nothing missing in Hatch's own manifest", () => {
    expect(mergeSlackManifest(HATCHS, HATCHS)).toEqual({ status: 'nothing-missing' });
  });

  it('finds nothing missing in a merged result', () => {
    expect(mergeSlackManifest(merged(older).text, HATCHS)).toEqual({ status: 'nothing-missing' });
  });

  it("keeps a scope Hatch does not ask for and the app's own /hatch command where they were", () => {
    const own = { command: '/hatch', description: 'Ours', url: 'https://hatch.example/command' };
    const other = { command: '/other', description: 'Another' };
    const { manifest, changes } = merged(
      pasted((m) => {
        m.features.slash_commands = [other, own];
        m.oauth_config.scopes.bot = ['search:read', ...SCOPES.slice(1)];
      }),
    );
    expect(manifest.features.slash_commands).toEqual([other, own]);
    expect(manifest.oauth_config.scopes.bot).toEqual(['search:read', ...SCOPES.slice(1), SCOPES[0]]);
    expect(changes).toEqual([{ path: 'oauth_config.scopes.bot', value: SCOPES[0], kind: 'added' }]);
  });

  it('adds the /hatch command beside the commands already there', () => {
    const other = { command: '/other', description: 'Another' };
    const { manifest, changes } = merged(
      pasted((m) => {
        m.features.slash_commands = [other];
      }),
    );
    expect(manifest.features.slash_commands).toEqual([other, HATCHS_COMMAND]);
    expect(changes).toEqual([{ path: 'features.slash_commands', value: HATCHS_COMMAND, kind: 'added' }]);
  });

  it('keeps the pasted order of a list, duplicates included', () => {
    const { manifest } = merged(
      pasted((m) => {
        m.oauth_config.scopes.bot = ['commands', 'commands'];
      }),
    );
    expect(manifest.oauth_config.scopes.bot).toEqual(['commands', 'commands', ...SCOPES.filter((s) => s !== 'commands')]);
  });

  it("switches the settings Hatch owns and leaves the app's other settings", () => {
    const { manifest, changes } = merged(
      pasted((m) => {
        m.features.app_home = { messages_tab_enabled: false, messages_tab_read_only_enabled: true };
        m.settings.socket_mode_enabled = false;
        m.settings.interactivity = { is_enabled: false };
        m.settings.org_deploy_enabled = true;
      }),
    );
    expect(manifest.settings.org_deploy_enabled).toBe(true);
    expect(changes).toEqual([
      { path: 'features.app_home.messages_tab_enabled', value: true, kind: 'switched' },
      { path: 'features.app_home.messages_tab_read_only_enabled', value: false, kind: 'switched' },
      { path: 'settings.socket_mode_enabled', value: true, kind: 'switched' },
      { path: 'settings.interactivity.is_enabled', value: true, kind: 'switched' },
    ]);
    expect(mergeSlackManifest(JSON.stringify(manifest), HATCHS)).toEqual({ status: 'nothing-missing' });
  });

  it('lists a whole missing object once, at its own path', () => {
    const { changes } = merged(
      pasted((m) => {
        delete m.features.app_home;
      }),
    );
    expect(changes).toEqual([
      {
        path: 'features.app_home',
        value: { messages_tab_enabled: true, messages_tab_read_only_enabled: false },
        kind: 'added',
      },
    ]);
  });

  it("keeps the pasted key order, and puts an added key after its object's own", () => {
    const { manifest } = merged(
      JSON.stringify({
        settings: { token_rotation_enabled: false, socket_mode_enabled: true },
        _metadata: { major_version: 1 },
        display_information: { name: 'Ours' },
      }),
    );
    expect(Object.keys(manifest)).toEqual(['settings', '_metadata', 'display_information', 'features', 'oauth_config']);
    expect(Object.keys(manifest.settings)).toEqual([
      'token_rotation_enabled',
      'socket_mode_enabled',
      'interactivity',
      'event_subscriptions',
      'org_deploy_enabled',
    ]);
    expect(manifest.display_information.name).toBe('Ours');
  });

  it('keeps a pasted value of another shape and merges nothing into it', () => {
    const text = pasted((m) => {
      m.features.unfurl_domains = 'elsewhere.example';
      m.features.slash_commands = { command: '/other' };
      m.settings.event_subscriptions = { bot_events: { app_mention: true } };
    });
    expect(mergeSlackManifest(text, HATCHS)).toEqual({ status: 'nothing-missing' });
  });

  it('adds a key that only the prototype would answer for', () => {
    const hatchs = JSON.stringify({ display_information: { name: 'Quacker' }, toString: 'ours' });
    const result = mergeSlackManifest(JSON.stringify({ display_information: { name: 'Ours' } }), hatchs);
    expect(result).toMatchObject({ status: 'merged', changes: [{ path: 'toString', value: 'ours', kind: 'added' }] });
  });

  it.each([
    ['{ "name": "secret-marker"', NOT_JSON_WORDS],
    ['', NOT_JSON_WORDS],
    ['["secret-marker"]', NOT_A_MANIFEST_WORDS],
    ['[]', NOT_A_MANIFEST_WORDS],
    ['null', NOT_A_MANIFEST_WORDS],
    ['{"fake":true}', NOT_A_MANIFEST_WORDS],
    ['{"display_information":{"name":7},"note":"secret-marker"}', NOT_A_MANIFEST_WORDS],
  ])('refuses %j without quoting it', (text, words) => {
    expect(mergeSlackManifest(text, HATCHS)).toEqual({ status: 'refused', words });
    expect(words).not.toContain('secret-marker');
  });

  it.each(['', '{}', 'not json'])("refuses when Hatch's own manifest is %j", (hatchs) => {
    expect(mergeSlackManifest(HATCHS, hatchs)).toEqual({ status: 'refused', words: NO_HATCH_MANIFEST_WORDS });
  });
});
