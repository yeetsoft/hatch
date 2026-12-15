/* The pure side of a project's known failures: which are active, which are
   stale, and whether a record may be sent. Nothing here touches React or the
   network; components/KnownFailuresDialog.tsx holds the state. Every field is
   plain text, and no function here makes it anything else. */

import type { KnownFailure, KnownFailureInput } from '../types';

/** A record not confirmed for this many days is marked as possibly stale. */
export const STALE_DAYS = 90;

/** The server's own bounds, measured after trimming. */
export const NAME_MAX = 200;
export const SUMMARY_MAX = 1000;
export const WHERE_MAX = 100;
export const EVIDENCE_MAX = 500;
export const NOTE_MAX = 300;

const DAY_MS = 86_400_000;

/** Active means not retired. */
export const isActive = (f: KnownFailure): boolean => f.retiredAt === null;

export const activeOf = (failures: KnownFailure[]): KnownFailure[] => failures.filter(isActive);

export const retiredOf = (failures: KnownFailure[]): KnownFailure[] => failures.filter((f) => !isActive(f));

/** True when the record is active and was last confirmed `STALE_DAYS` or more
    before `now`. A retired record is never stale; a date that does not parse is
    not stale either, since nothing can be said of it. */
export function isStale(f: KnownFailure, now: Date): boolean {
  if (!isActive(f)) return false;

  const confirmed = Date.parse(f.confirmedAt);
  if (Number.isNaN(confirmed)) return false;

  return now.getTime() - confirmed >= STALE_DAYS * DAY_MS;
}

/** Characters the server will count in `text`: it trims first. */
export const lengthOf = (text: string): number => text.trim().length;

/** The count under a box: "12 of 300". */
export const countOf = (text: string, max: number): string => `${lengthOf(text)} of ${max}`;

/** Whether `input` may be sent: the three required fields present, a name on
    one line, and every field within its bound. */
export function canRecord(input: KnownFailureInput): boolean {
  const name = input.name.trim();
  const summary = input.summary.trim();
  const evidence = input.evidence.trim();
  const where = (input.where ?? '').trim();

  return (
    name.length > 0 &&
    name.length <= NAME_MAX &&
    !/[\r\n]/.test(name) &&
    summary.length > 0 &&
    summary.length <= SUMMARY_MAX &&
    evidence.length > 0 &&
    evidence.length <= EVIDENCE_MAX &&
    where.length <= WHERE_MAX
  );
}

/** What the Projects page's button says: the number, or a dash where the read
    is pending or failed. */
export const countLabel = (n: number | null): string => (n === null ? '—' : String(n));
