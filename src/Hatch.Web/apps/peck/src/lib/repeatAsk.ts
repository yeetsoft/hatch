import { fold } from './findPeople';

/** The words that carry no meaning in an ask, left out before two asks are compared. */
const SMALL_WORDS = new Set(['a', 'an', 'the', 'to', 'for', 'of', 'on', 'in', 'with', 'and', 'it']);

/** The kind of comment that counts a todo as asked again, as the route names it. */
export const REPEAT_KIND = 'repeat';

/** The words of an ask: accents and capitals folded, anything but a letter or digit a gap, small words and repeats dropped. */
export function askWords(text: string): string[] {
  const words = fold(text)
    .replace(/[^\p{L}\p{N}]+/gu, ' ')
    .split(' ')
    .filter((word) => word !== '' && !SMALL_WORDS.has(word));
  return [...new Set(words)];
}

/** A line's words as one comparable text: the same for any two lines that say the same words. */
export const wordsKey = (title: string): string => askWords(title).join(' ');

/**
 * The open todo `title` asks for again, or undefined. Only open todos are
 * considered. A todo matches where the line shares at least two of its words
 * and leaves at most one of the line's own words out. The best is the one
 * sharing most; a tie goes to the one with fewer words the line lacks, then to
 * the first in list order.
 */
export function findRepeat<T extends { state: string; title: string }>(title: string, todos: readonly T[]): T | undefined {
  const line = askWords(title);
  if (line.length === 0) return undefined;
  let best: { todo: T; shared: number; extra: number } | undefined;
  for (const todo of todos) {
    if (todo.state !== 'open') continue;
    const words = askWords(todo.title);
    const shared = line.filter((word) => words.includes(word)).length;
    if (shared < 2 || line.length - shared > 1) continue;
    const extra = words.length - shared;
    if (!best || shared > best.shared || (shared === best.shared && extra < best.extra)) best = { todo, shared, extra };
  }
  return best?.todo;
}

type Comment = { kind: string };

/** The comment counts the todo as asked again. */
export const isRepeat = (comment: Comment): boolean => comment.kind === REPEAT_KIND;

/** How many times the todo was asked: once, and again for each repeat ask among its comments. */
export const timesAsked = (todo: { comments: readonly Comment[] }): number => 1 + todo.comments.filter(isRepeat).length;

/** The body of a repeat-ask comment: who asked again and in which meeting, where they are known. */
export function repeatBody({ askedBy, meeting }: { askedBy?: { name?: string }; meeting?: string } = {}): string {
  const by = askedBy?.name ? ` by ${askedBy.name}` : '';
  const at = meeting ? ` in ${meeting}` : '';
  return `Asked again${by}${at}.`;
}
