/**
 * A length of time in words: "under a minute", "41 min", "2 h 05 min". Whole
 * minutes, floored. A number that is not a time (not finite, or negative) reads
 * as under a minute rather than throwing.
 */
export function timeWords(seconds: number): string {
  const minutes = Number.isFinite(seconds) && seconds > 0 ? Math.floor(seconds / 60) : 0;
  if (minutes < 1) return 'under a minute';
  if (minutes < 60) return `${minutes} min`;
  return `${Math.floor(minutes / 60)} h ${String(minutes % 60).padStart(2, '0')} min`;
}
