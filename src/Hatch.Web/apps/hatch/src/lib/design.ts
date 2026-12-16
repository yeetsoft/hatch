import { agoPhrase } from './claim';

/**
 * The sentence a Design mark reads on hover, on the board card, the peek and
 * the issue page's facts.
 *
 * `designedAt` is when the design was done, not when a person ticked the
 * mark, so it is null while the issue waits for its design session and set
 * once that session is over. A marked issue with no `designedAt` says what
 * the mark asks for; one with it says how long ago the design was done.
 */
export function designMarkTitle(designedAt: string | null | undefined, now: Date = new Date()): string {
  if (!designedAt) {
    return 'Design - a design session runs before this is broken down, and asks before it chooses';
  }
  // A date nobody can read still says the design is done; `agoPhrase` would
  // call it `never`, which says the opposite.
  if (Number.isNaN(Date.parse(designedAt))) return 'Designed';
  return `Designed ${agoPhrase(designedAt, now)}`;
}
