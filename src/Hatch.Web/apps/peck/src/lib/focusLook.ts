/** The looks Focus can wear, in the order its menu offers them. Night is where it starts. */
export const LOOKS = ['night', 'day', 'orange'] as const;

export type Look = (typeof LOOKS)[number];

/** What each look is called in the menu. */
export const LOOK_NAMES: Record<Look, string> = { night: 'Night', day: 'Day', orange: 'Orange' };

/**
 * Where the choice is kept: this phone's own storage, under Peck's own name.
 * One choice for every list, never sent anywhere, and nothing signing out clears.
 */
export const LOOK_KEY = 'peck.focus.look';

export function isLook(value: unknown): value is Look {
  return typeof value === 'string' && (LOOKS as readonly string[]).includes(value);
}

/**
 * The look the person chose, or night. A store that throws (storage turned off,
 * or not there) or holds anything else reads as night, and says nothing.
 */
export function readLook(): Look {
  try {
    const stored = globalThis.localStorage?.getItem(LOOK_KEY);
    return isLook(stored) ? stored : 'night';
  } catch {
    return 'night';
  }
}

/** Keeps the choice. A store that cannot be written is not worth an error: the look holds until the page is reloaded. */
export function writeLook(look: Look): void {
  try {
    globalThis.localStorage?.setItem(LOOK_KEY, look);
  } catch {
    // Not kept: Focus opens in night next time, which is where it began.
  }
}
