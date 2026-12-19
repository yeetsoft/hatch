/**
 * The rules for adding what Hatch's Slack app manifest asks for to a manifest
 * pasted from an existing app: what is added, what is switched, and what stays
 * as it was.
 *
 * Pulled out of the Chat page as lib/homeScreen.ts is, so each can be tested
 * without a DOM runner.
 *
 * The pasted text is somebody's own. No refusal, thrown error or log line may
 * carry any of it, since the client logger sends those to the server.
 */

export const NOT_JSON_WORDS =
  "That is not JSON. On the app's manifest page in Slack, choose JSON and copy all of it.";

export const NOT_A_MANIFEST_WORDS = 'That is JSON, but not a Slack app manifest.';

export const NO_HATCH_MANIFEST_WORDS = "Hatch's own manifest has not loaded, so there is nothing to merge with.";

/** One thing the merge did, at a dotted path such as `settings.event_subscriptions.bot_events`. */
export interface ManifestChange {
  path: string;
  value: unknown;
  kind: 'added' | 'switched';
}

export type ManifestMerge =
  | { status: 'merged'; text: string; changes: ManifestChange[] }
  | { status: 'nothing-missing' }
  | { status: 'refused'; words: string };

type JsonObject = Record<string, unknown>;

/** The one list of objects in a manifest; every other list Hatch writes is a list of strings. */
const SLASH_COMMANDS = 'features.slash_commands';

/** The switches Hatch cannot run without, so its value wins over the pasted one. */
const HATCHS_SWITCHES = new Set([
  'settings.socket_mode_enabled',
  'settings.interactivity.is_enabled',
  'features.app_home.messages_tab_enabled',
  'features.app_home.messages_tab_read_only_enabled',
]);

const isObject = (value: unknown): value is JsonObject =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const isManifest = (value: unknown): value is JsonObject =>
  isObject(value) && isObject(value.display_information) && typeof value.display_information.name === 'string';

/** The parsed text, or undefined when it is not JSON. The parser's own message quotes its input, so it is dropped. */
function read(text: string): unknown {
  try {
    return JSON.parse(text.trim());
  } catch {
    return undefined;
  }
}

function addToList(theirs: unknown[], ours: unknown[], path: string, changes: ManifestChange[]): void {
  const isThere =
    path === SLASH_COMMANDS
      ? (entry: unknown) =>
          isObject(entry) && theirs.some((other) => isObject(other) && other.command === entry.command)
      : (entry: unknown) => theirs.includes(entry);
  for (const value of ours) {
    if (isThere(value)) continue;
    theirs.push(value);
    changes.push({ path, value, kind: 'added' });
  }
}

/** Adds to `theirs` what `ours` has and it lacks, noting each change. A value of another shape is left alone. */
function walk(theirs: JsonObject, ours: JsonObject, parent: string, changes: ManifestChange[]): void {
  for (const [key, value] of Object.entries(ours)) {
    const path = parent === '' ? key : `${parent}.${key}`;
    // hasOwn, so that a key such as `toString` is not found on the prototype.
    if (!Object.hasOwn(theirs, key)) {
      theirs[key] = value;
      changes.push({ path, value, kind: 'added' });
      continue;
    }
    const present = theirs[key];
    if (isObject(value)) {
      if (isObject(present)) walk(present, value, path, changes);
    } else if (Array.isArray(value)) {
      if (Array.isArray(present)) addToList(present, value, path, changes);
    } else if (HATCHS_SWITCHES.has(path) && present !== value) {
      theirs[key] = value;
      changes.push({ path, value, kind: 'switched' });
    }
  }
}

/** The pasted manifest with what Hatch's own asks for added, both given as text. */
export function mergeSlackManifest(pasted: string, hatchs: string): ManifestMerge {
  const theirs = read(pasted);
  if (theirs === undefined) return { status: 'refused', words: NOT_JSON_WORDS };
  if (!isManifest(theirs)) return { status: 'refused', words: NOT_A_MANIFEST_WORDS };
  const ours = read(hatchs);
  if (!isManifest(ours)) return { status: 'refused', words: NO_HATCH_MANIFEST_WORDS };

  const changes: ManifestChange[] = [];
  walk(theirs, ours, '', changes);
  if (changes.length === 0) return { status: 'nothing-missing' };
  return { status: 'merged', text: JSON.stringify(theirs, null, 2), changes };
}
