/* The small pieces the filtered reads share: reading a repeated or optional
   query field, and the wording a text match goes by. */

import type { Issue } from '../../types';
import type { DemoState } from './state';

/** Every value a repeated field carries, as numbers, dropping what is not one. */
export function numbersOf(query: URLSearchParams, name: string): number[] {
  return query
    .getAll(name)
    .map(Number)
    .filter((value) => Number.isInteger(value));
}

/** A whole number from the query, or `fallback` where it is absent or not one. */
export function countOf(query: URLSearchParams, name: string, fallback: number): number {
  const value = Number(query.get(name));
  return query.has(name) && Number.isInteger(value) && value >= 0 ? value : fallback;
}

/** Whether `text` holds `needle`, ignoring case. An empty needle is held by everything. */
export function holds(text: string, needle: string): boolean {
  return text.toLowerCase().includes(needle.toLowerCase());
}

/** Whether `issue` hangs, at any depth, under `ancestorKey`. The issue is not under itself. */
export function isUnder(state: DemoState, issue: Issue, ancestorKey: string): boolean {
  const byKey = new Map(state.issues.map((other) => [other.key, other]));
  const seen = new Set<string>();
  let parentKey = issue.parentKey;
  while (parentKey !== null && !seen.has(parentKey)) {
    if (parentKey === ancestorKey) return true;
    seen.add(parentKey);
    parentKey = byKey.get(parentKey)?.parentKey ?? null;
  }
  return false;
}

/** A moment from a `from` or `to` field, as the span it names: `YYYY-MM-DD` is
    the whole of that day, anything else the instant. `end` is not included. */
function span(value: string | null): { start: number; end: number } | null {
  if (value === null || value === '') return null;
  const start = Date.parse(value);
  if (Number.isNaN(start)) return null;
  return { start, end: start + (/^\d{4}-\d{2}-\d{2}$/.test(value) ? 86_400_000 : 1) };
}

/** Whether `at` falls from `from` to the end of `to`: either may be absent, and
    an absent `at` is outside any bound. */
export function withinDates(at: string | null, from: string | null, to: string | null): boolean {
  const low = span(from);
  const high = span(to);
  if (low === null && high === null) return true;
  if (at === null) return false;
  const time = Date.parse(at);
  return (low === null || time >= low.start) && (high === null || time < high.end);
}
