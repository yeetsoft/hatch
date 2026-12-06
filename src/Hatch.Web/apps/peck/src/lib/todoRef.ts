import { findTodo } from '../keep/overlay';
import type { ShownList, ShownTodo } from '../keep/types';

/**
 * The todo an address names: by its own key, or, for one made on this phone
 * and not yet sent, by the id of the `make` that made it. `madeKeys` carries
 * that id forward once Hatch has answered, so a page opened before the key
 * arrived keeps finding the same todo after it does.
 */
export function resolveTodo(list: ShownList, ref: string): ShownTodo | undefined {
  const direct = findTodo(list.full, ref);
  if (direct) return direct;

  const real = list.madeKeys?.[ref];
  return real === undefined ? undefined : findTodo(list.full, real);
}
