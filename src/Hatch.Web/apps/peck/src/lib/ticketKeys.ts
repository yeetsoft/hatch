/**
 * What a ticket key looks like in a note: the server's own pattern (`WorkSessions.KeyPattern`), so Peck links
 * exactly the keys Hatch reads. Two to six letters or digits starting with a letter, a dash, and a number with
 * no leading zero, not touching another letter, digit or underscore. Build a fresh one for each use: it is global.
 */
export const KEY_SOURCE = '(?<![A-Za-z0-9_])([A-Za-z][A-Za-z0-9]{1,5})-([1-9][0-9]{0,8})(?![A-Za-z0-9_])';
export const keyPattern = (): RegExp => new RegExp(KEY_SOURCE, 'g');

/** The keys named in `text`, upper-cased, once each, in order of first appearance. */
export function keysIn(text: string): string[] {
  const seen = new Set<string>();
  for (const match of text.matchAll(keyPattern())) seen.add(`${match[1]}-${match[2]}`.toUpperCase());
  return [...seen];
}

const SPACE = /\s/;

/**
 * `key` written into `text` in place of the selection `start` to `end`, and where the caret goes after it. A space
 * goes before the key unless it follows whitespace or the start, and after it unless whitespace or the end follows.
 * Answers null where the result would be longer than `max`, so a box with a limit is never written past it.
 */
export function insertAtCaret(text: string, start: number, end: number, key: string, max?: number): { text: string; caret: number } | null {
  const from = Math.max(0, Math.min(start, text.length));
  const to = Math.max(from, Math.min(end, text.length));
  const before = text.slice(0, from);
  const after = text.slice(to);
  const lead = before === '' || SPACE.test(before[before.length - 1]) ? '' : ' ';
  const trail = after === '' || SPACE.test(after[0]) ? '' : ' ';
  const written = `${lead}${key}${trail}`;
  const next = `${before}${written}${after}`;
  if (max !== undefined && next.length > max) return null;
  // The caret stands after the key, before any space written after it.
  return { text: next, caret: before.length + lead.length + key.length };
}

/** What stands beside **Ticket** where the key will not fit in a box with a limit. */
export const wontFitWords = (limit: number): string => `That key will not fit in ${limit} characters.`;
