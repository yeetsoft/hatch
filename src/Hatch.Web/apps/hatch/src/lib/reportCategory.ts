/* The category choice the report pages keep in their address - the one place
   that reads and writes it, so the Consumption, Cumulative flow and Time split
   pages say it the same way.

   The routes take `feature`, `bug` or `none` and refuse any other word, so a
   word this table does not know reads as Any and is never sent. */

import { CATEGORIES } from './category';
import type { Category } from './category';

/** The URL's name for the choice. */
export const CATEGORY = 'category';

/** The category the URL names, or null for Any - nothing named, or a word the
    routes would refuse. */
export function resolveCategory(params: URLSearchParams): Category | null {
  const given = params.get(CATEGORY);

  return CATEGORIES.find((step) => step.name === given)?.name ?? null;
}

/** A copy of `params` with the category set; null, Any, writes nothing. Every
    other param is kept; the input is never mutated. */
export function withCategory(params: URLSearchParams, category: Category | null): URLSearchParams {
  const next = new URLSearchParams(params);
  next.delete(CATEGORY);
  if (category !== null) next.set(CATEGORY, category);

  return next;
}

/** The options a Category control offers: Any, then each category by its word. */
export const CATEGORY_OPTIONS = [
  { value: '', text: 'Any' },
  ...CATEGORIES.map((step) => ({ value: step.name as string, text: step.word })),
];
