/**
 * What in Peck is in use, so a new version never takes over under it. Any part
 * of Peck says it is busy with `holdBusy` and says it is done by calling what
 * that returns. While anything is held, no version takes over (quiet.ts).
 */
const holds = new Set<{ reason: string }>();

/**
 * Says Peck is busy for `reason`. Every call is a hold of its own, so two busy
 * things never let each other go, even for the same reason. The returned
 * release is safe to call twice.
 */
export function holdBusy(reason: string): () => void {
  const hold = { reason };
  holds.add(hold);
  return () => {
    holds.delete(hold);
  };
}

/** Whether anything is busy now. */
export function isBusy(): boolean {
  return holds.size > 0;
}

/** The reason of every hold, one for each, for a test to read. */
export function busyReasons(): string[] {
  return [...holds].map(({ reason }) => reason);
}
