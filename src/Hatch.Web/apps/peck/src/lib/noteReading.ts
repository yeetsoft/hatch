import type { ShownTodo } from '../keep';
import type { Reading } from './readLine';

/**
 * What a captured line set, as the chips under it draw it: the fields the todo
 * now has, in the shape `readLine` answers. `today` is whether the todo stands
 * above the person's line (the caller knows; this does not).
 */
export function noteReading(todo: ShownTodo, today: boolean): Reading {
  const reading: Reading = { title: todo.title, today, needsTicket: todo.needsTicket === true };
  if (todo.askedBy) reading.askedBy = { name: todo.askedBy.name, ...(todo.askedBy.personId ? { personId: todo.askedBy.personId } : {}) };
  if (todo.assignee?.kind === 'person') reading.assignee = { personId: todo.assignee.id, name: todo.assignee.name };
  if (todo.dueAt) reading.dueAt = todo.dueAt;
  return reading;
}
