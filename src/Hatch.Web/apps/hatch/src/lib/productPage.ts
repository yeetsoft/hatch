/* One product area's page, apart from the components that draw it: its addresses, the tab the address names, the
   weekly lines and the cost by level. Nothing here touches React or the DOM. */

import { scopedPath, scopeSearch, SCOPE } from './scope';
import type { ScaleLevel } from './readinessLadder';
import type { AreaNumber, ProjectEvent, ReadinessAreaCost } from '../types';

const WEEK_MS = 7 * 86_400_000;

/** How many weeks a line runs back over. */
export const WEEKS = 26;

/** An area's own page, with the scope on it. */
export const productPagePath = (id: number, scopeKeys: string[]): string => scopedPath(`/readiness/products/${id}`, scopeKeys);

/** The page that asks for an area's next levels and reads what a session drafted for it, with the scope on it. */
export const nextLevelsPath = (id: number, scopeKeys: string[]): string => scopedPath(`/readiness/products/${id}/next-levels`, scopeKeys);

/** Drafts counted at levels, lowest first, said once: `1 draft at Level 5`, `2 drafts at Level 5, 1 at Level 6`. Null
    with none. */
export function draftSummary(counts: readonly { level: number; count: number }[], label: string = 'Level'): string | null {
  const held = counts.filter((c) => c.count > 0).sort((a, b) => a.level - b.level);
  if (held.length === 0) return null;

  const total = held.reduce((sum, c) => sum + c.count, 0);
  const [first, ...rest] = held;

  return [
    `${first.count} ${total === 1 ? 'draft' : 'drafts'} at ${label} ${first.level}`,
    ...rest.map((c) => `${c.count} at ${label} ${c.level}`),
  ].join(', ');
}

/** The chart with the area open, which is what *Back to the list* leads to for now. */
export function chartPath(id: number | undefined, scopeKeys: string[]): string {
  const params = new URLSearchParams({ view: 'report' });
  if (id !== undefined) params.set('area', String(id));
  if (scopeKeys.length > 0) params.set(SCOPE, scopeKeys.join(','));
  return `/portfolio${scopeSearch(params)}`;
}

export const PRODUCT_TABS = [
  { value: 'overview', label: 'Overview' },
  { value: 'capabilities', label: 'Capabilities' },
  { value: 'history', label: 'History' },
  { value: 'numbers', label: 'Numbers' },
  { value: 'cost', label: 'Cost' },
] as const;

export type ProductTab = (typeof PRODUCT_TABS)[number]['value'];

/** The tab `?tab=` names: Overview where it names none, or none there is. */
export function tabInAddress(params: URLSearchParams): ProductTab {
  const value = params.get('tab');
  return PRODUCT_TABS.find((t) => t.value === value)?.value ?? 'overview';
}

/** A copy of `params` naming `tab`. Overview is the default, so it names none. */
export function withTab(params: URLSearchParams, tab: ProductTab): URLSearchParams {
  const next = new URLSearchParams(params);
  if (tab === 'overview') next.delete('tab');
  else next.set('tab', tab);
  return next;
}

/** The id an address names, or undefined where it is not a positive whole number. */
export const idInPath = (value: string | undefined): number | undefined =>
  value !== undefined && /^[1-9]\d*$/.test(value) ? Number(value) : undefined;

/** The instant each of the last `weeks` weeks ends, oldest first; the last one is now. */
export function weekEnds(now: Date, weeks: number): number[] {
  return Array.from({ length: weeks }, (_, i) => now.getTime() - (weeks - 1 - i) * WEEK_MS);
}

/** The level an area stood at as each week ended, from its `level_changed` events; null before the first. */
export function levelByWeek(events: readonly ProjectEvent[], now: Date, weeks: number): (number | null)[] {
  const changes = events
    .filter((e) => e.kind === 'level_changed' && typeof e.payload?.to === 'number')
    .map((e) => ({ at: Date.parse(e.at), to: e.payload!.to as number }))
    .sort((a, b) => a.at - b.at);

  return weekEnds(now, weeks).map((end) => changes.filter((c) => c.at <= end).at(-1)?.to ?? null);
}

export interface NumberLine {
  name: string;
  /** What the name last read as each week ended, carried forward; null before the first reading. */
  values: (number | null)[];
}

/** Each number's line, by name. A reading older than the first week is what that week opens on. */
export function numbersByWeek(rows: readonly AreaNumber[], now: Date, weeks: number): NumberLine[] {
  const days = weekEnds(now, weeks).map((end) => new Date(end).toISOString().slice(0, 10));
  const names = [...new Set(rows.map((r) => r.name))].sort();

  return names.map((name) => {
    const own = rows.filter((r) => r.name === name).sort((a, b) => a.day.localeCompare(b.day));
    return { name, values: days.map((day) => own.filter((r) => r.day <= day).at(-1)?.value ?? null) };
  });
}

/**
 * An SVG path through `points`, spread evenly across `width`, broken wherever one is null. `domain` is what the
 * bottom and top of `height` stand for; left out, it runs from 0, or the lowest value under it, to the highest. A
 * point with nothing either side of it is a dash one step long, or as much of one as fits, so a first week can be seen.
 */
export function linePath(points: readonly (number | null)[], width: number, height: number, domain?: readonly [number, number]): string {
  const known = points.filter((p): p is number => p !== null);
  if (known.length === 0) return '';

  const [low, high] = domain ?? [Math.min(0, ...known), Math.max(0, ...known)];
  const x = (i: number) => (points.length > 1 ? (i * width) / (points.length - 1) : width / 2);
  const y = (value: number) => (high === low ? height / 2 : height - ((value - low) / (high - low)) * height);
  const round = (n: number) => Math.round(n * 100) / 100;
  const half = points.length > 1 ? width / (points.length - 1) / 2 : width / 2;

  return points
    .map((value, i) => {
      if (value === null) return '';
      const at = `${round(x(i))} ${round(y(value))}`;
      if ((points[i - 1] ?? null) !== null) return `L${at}`;
      if ((points[i + 1] ?? null) !== null) return `M${at}`;
      return `M${round(Math.max(0, x(i) - half))} ${round(y(value))}H${round(Math.min(width, x(i) + half))}`;
    })
    .join('');
}

export interface CostRow {
  level: number | null;
  /** `6 Shown in a relevant setting`, or `No level` for the part no climb filed one for. */
  name: string;
  spentUsd: number;
  unpricedSessions: number;
}

/** An area's cost by level, highest first, the part with no level last. */
export function costRows(cost: ReadinessAreaCost, levels: readonly ScaleLevel[]): CostRow[] {
  return [...cost.byLevel]
    .sort((a, b) => (b.level ?? -1) - (a.level ?? -1))
    .map((part) => {
      const own = levels.find((l) => l.level === part.level);
      const name = part.level === null ? 'No level' : `${part.level}${own ? ` ${own.name}` : ''}`;
      return { level: part.level, name, spentUsd: part.spentUsd, unpricedSessions: part.unpricedSessions };
    });
}
