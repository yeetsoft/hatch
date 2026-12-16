import { agoPhrase } from './claim';

/**
 * The sentence a Design mark reads on hover, on the board card and the peek.
 *
 * `designedAt` is when the mark was turned on; `designDoneAt` is when the
 * design itself was finished, and is empty while the issue waits for it. A
 * marked issue with no `designDoneAt` says how long ago it was marked; one
 * with it says how long ago it was designed.
 *
 * A date nobody can read drops the time rather than reach the page as
 * `never`, which `agoPhrase` would say and which means something else.
 */
export function designMarkTitle(
  designedAt: string | null | undefined,
  designDoneAt: string | null | undefined,
  now: Date = new Date(),
): string {
  if (designDoneAt) {
    return readable(designDoneAt) ? `Designed ${agoPhrase(designDoneAt, now)}` : 'Designed';
  }
  return designedAt && readable(designedAt)
    ? `Marked for design ${agoPhrase(designedAt, now)}`
    : 'Marked for design';
}

/**
 * What the issue page's facts say on the `Design` field of a marked issue:
 * `Waiting for design` until the design is done, then how long ago it was.
 */
export function designStateFact(designDoneAt: string | null | undefined, now: Date = new Date()): string {
  if (!designDoneAt) return 'Waiting for design';
  return readable(designDoneAt) ? `Designed ${agoPhrase(designDoneAt, now)}` : 'Designed';
}

function readable(date: string): boolean {
  return !Number.isNaN(Date.parse(date));
}
