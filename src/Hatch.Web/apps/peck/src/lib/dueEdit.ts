/** What a due date is worth in the picker: its day, as `YYYY-MM-DD`, or nothing. A date with a time shows its day. */
export function dueDay(dueAt: string | null): string {
  const day = /^\d{4}-\d{2}-\d{2}/.exec(dueAt ?? '');
  return day ? day[0] : '';
}

/**
 * What picking `picked` as the due date comes to: the day alone, `''` to clear,
 * nothing where it is the day the todo already has or is not a day.
 */
export function dueOutcome(current: string | null, picked: string): { kind: 'keep' } | { kind: 'save'; to: string } {
  const to = picked.trim();
  if (to !== '' && !/^\d{4}-\d{2}-\d{2}$/.test(to)) return { kind: 'keep' };
  return to === dueDay(current) ? { kind: 'keep' } : { kind: 'save', to };
}
