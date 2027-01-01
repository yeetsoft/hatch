/* The `category` filter the report reads share, by the server's own rule: a
   ticket counts as its own category, or as bug where it names none and is of
   the bug type. Nothing walks up the tree. */

import { CATEGORIES } from '../../../lib/category';
import type { Category } from '../../../lib/category';
import type { Issue } from '../../../types';

/** The category the query names, or null for every ticket - nothing named, or a
    word the demo does not know, which reads as no filter. */
export function categoryAsked(query: URLSearchParams): Category | null {
  const given = query.get('category')?.trim().toLowerCase();

  return CATEGORIES.find((step) => step.name === given)?.name ?? null;
}

/** The category a ticket counts as. A ticket set to none, or with no category at all, is bug where it is of the bug type. */
export function categoryOf(issue: Issue): Category {
  return issue.category && issue.category !== 'none' ? issue.category : issue.type === 'bug' ? 'bug' : 'none';
}

/** Whether `issue` is in the category asked; every ticket is where none is. */
export function inCategory(issue: Issue, asked: Category | null): boolean {
  return asked === null || categoryOf(issue) === asked;
}
