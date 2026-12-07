import type { PeckMe } from '../keep';

/**
 * What Peck does with Hatch's answer to "who is this". A refusal sends the
 * browser to sign in only where the phone holds no copy of any list: with
 * nothing kept there is nothing to lose and nothing to show. Where a copy is
 * held the page stays, keeps everything, and the strip asks for the sign-in.
 *
 * `copy` is the lists the phone holds; one that cannot be read counts as none.
 * `leave` is the sign-in redirect. Any other answer passes through.
 */
export async function leaveIfNothingKept(answer: PeckMe, copy: () => Promise<readonly unknown[]>, leave: () => void): Promise<PeckMe> {
  if (answer.kind !== 'refused') return answer;
  const kept = await copy().catch(() => []);
  if (kept.length > 0) return answer;
  leave();
  return { kind: 'loading' };
}
