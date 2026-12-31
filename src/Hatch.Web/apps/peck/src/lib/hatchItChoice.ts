/**
 * The project and type the person last filed a ticket from a todo into, for each list: this phone's own storage,
 * under Peck's own name, never sent anywhere and nothing signing out clears (as the look is: `lib/focusLook.ts`).
 */

/** The types a ticket can be filed as, in the order a screen offers them. The board's New issue dialog starts on `work`. */
export const TYPES = ['work', 'epic', 'story', 'task', 'bug'] as const;

export type FilingType = (typeof TYPES)[number];

/** The type a list starts on until the person chooses another. */
export const DEFAULT_TYPE: FilingType = 'work';

/** What was chosen: the key of a project, or null for none chosen, and a type. */
export type HatchItChoice = { project: string | null; type: string };

/** Where one list's choice is kept: the list's key. */
export const choiceKey = (list: string): string => `peck.hatchit.${list}`;

const isType = (value: unknown): value is FilingType => typeof value === 'string' && (TYPES as readonly string[]).includes(value);

const DEFAULT: HatchItChoice = { project: null, type: DEFAULT_TYPE };

/**
 * The choice made for `list`. A project no longer among `offered` (keys, as the phone holds them) reads as none
 * chosen. A missing, unparsable or off-list type reads as `work`. A store that throws, or holds anything that is
 * not a choice, reads as the default, and says nothing.
 */
export function readChoice(list: string, offered: readonly string[]): HatchItChoice {
  try {
    const stored = globalThis.localStorage?.getItem(choiceKey(list));
    if (stored === null || stored === undefined) return { ...DEFAULT };
    const parsed: unknown = JSON.parse(stored);
    if (typeof parsed !== 'object' || parsed === null) return { ...DEFAULT };
    const { project, type } = parsed as Record<string, unknown>;
    return {
      project: typeof project === 'string' && offered.includes(project) ? project : null,
      type: isType(type) ? type : DEFAULT_TYPE,
    };
  } catch {
    return { ...DEFAULT };
  }
}

/** Keeps the choice for `list`. A store that cannot be written is not worth an error: the choice holds until the page is reloaded. */
export function writeChoice(list: string, project: string | null, type: string): void {
  try {
    globalThis.localStorage?.setItem(choiceKey(list), JSON.stringify({ project, type }));
  } catch {
    // Not kept: the list opens on the default next time.
  }
}
