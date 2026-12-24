import { HttpError, message } from './errors';
import type { ProjectLadder } from '../types';

/**
 * What the ladder box on the project dialog says about a ladder, and about a
 * write of one that was refused. Plain functions, so the section's words are
 * checked without rendering it.
 */

/** The sentence a project with no ladder is told it reads. */
export const HOUSE_SCALE = 'The project will read the house scale.';

/** What a 409 on a write says: the version the box was read at is no longer the ladder's. */
export const LADDER_CHANGED = 'The ladder changed since it was read. Reload it to see the change, then make yours again.';

/** Whether a ladder has been written and not since cleared. */
export function hasLadder(ladder: ProjectLadder): boolean {
  return ladder.yaml.trim() !== '';
}

/** Whether a refusal says the version written against is stale. */
export function isStale(err: unknown): boolean {
  return err instanceof HttpError && err.status === 409;
}

/**
 * The lines to show under the box for a refused write: each of a `400`'s
 * `faults` on its own, else a plain-string body (a YAML that did not parse),
 * else whatever the refusal says.
 */
export function ladderFaults(err: unknown): string[] {
  if (err instanceof HttpError) {
    const body = err.body;
    if (body !== null && typeof body === 'object' && 'faults' in body) {
      const faults = (body as { faults: unknown }).faults;
      if (Array.isArray(faults)) {
        const lines = faults.filter((fault): fault is string => typeof fault === 'string' && fault.trim() !== '');
        if (lines.length > 0) return lines;
      }
    }
    if (typeof body === 'string' && body.trim() !== '') return [body];
  }
  return [message(err)];
}

/** Who last changed the ladder, and when - or that there is none, so the house scale reads. */
export function ladderStamp(ladder: ProjectLadder): string {
  if (!hasLadder(ladder)) return `This project has no ladder. It reads the house scale.`;
  const by = ladder.updatedBy ?? 'unknown';
  const on = ladder.updatedAt ? new Date(ladder.updatedAt).toLocaleDateString() : 'an unknown date';
  return `Version ${ladder.version}, last changed by ${by} on ${on}.`;
}

/** Whether the box holds something other than the ladder as it was read. */
export function ladderDirty(text: string, ladder: ProjectLadder): boolean {
  return text.trim() !== ladder.yaml.trim();
}

/** Whether saving the box would clear a ladder that exists, which asks first. */
export function ladderClears(text: string, ladder: ProjectLadder): boolean {
  return text.trim() === '' && hasLadder(ladder);
}
