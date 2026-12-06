import type { ShownTodo } from '../keep';
import type { ListShape } from './listShape';

/**
 * Whether the person has this todo or nobody does: unassigned, or given to
 * the list's owner by name. A todo somebody else was given is theirs to do.
 * The inbox and Focus draw this one line.
 */
export function isMine(todo: Pick<ShownTodo, 'assignee'>, ownerName?: string): boolean {
  return todo.assignee === null || todo.assignee.name === ownerName;
}

/**
 * The todo Focus opens on: the first above the person's line, in rank order,
 * that is theirs or nobody's. `shape.before` already leaves out a todo waiting
 * on a ticket, so none of those is chosen. Undefined where nothing qualifies.
 */
export function topTodo(shape: Pick<ListShape, 'before'>, ownerName?: string): ShownTodo | undefined {
  return shape.before.find((todo) => isMine(todo, ownerName));
}
