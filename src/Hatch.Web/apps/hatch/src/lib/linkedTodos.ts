import type { TodoLink } from '../types';

/* The words an issue's page says a linked todo is tied to it in. One line
   each, from the issue's side: the todo is the subject of the first and last,
   the issue of the middle one, as the three links are. */
const WORDS: Record<TodoLink, string> = {
  'pulled-in': 'Pulled in from this ticket',
  filed: 'This ticket was filed from it',
  waits: 'Waits on this ticket',
};

/** The sentence for one way a todo is linked to the issue being read. */
export function linkWords(link: TodoLink): string {
  return WORDS[link];
}

/**
 * Where a todo is in Peck. Peck is a separate app served beside the board, so
 * this is an address for a plain `<a href>`, never a router link.
 */
export function peckTodoHref(listKey: string, todoKey: string): string {
  return `/peck/lists/${encodeURIComponent(listKey)}/todos/${encodeURIComponent(todoKey)}`;
}
