/** Turns what a caller asks for into the change that is kept: checked against what is shown, and saying what the person saw. */

import { MOST_NEIGHBOURS, type ChangeInput, type EditFields, type EditInput, type WireChange } from './changes';
import { findTodo } from './overlay';
import type { ShownList, ShownTodo } from './types';

/**
 * The change as it will be sent, and the list it is for. `shown` is every list
 * as the screen has it. Throws where it names a list or a todo that is not there.
 */
export function prepare(input: ChangeInput, shown: ShownList[]): WireChange & { list: string } {
  if (input.kind === 'make') {
    return { ...input, list: listCalled(shown, input.list).key };
  }

  if (input.kind === 'today') {
    const list = listCalled(shown, input.list);
    if (input.after !== '' && !findTodo(list.full, input.after)) throw unknownTodo(input.after);
    return { ...input, list: list.key };
  }

  // A pick names a held change, not a todo, and so no list: Hatch finds both from the change.
  if (input.kind === 'pick') return { ...input, list: '' };

  // A clock change is about the person, so it names no list either.
  if (input.kind === 'clock') return { ...input, list: '' };

  const { list, todo } = holding(shown, input.todo);

  switch (input.kind) {
    case 'edit':
      return { ...input, list, fields: whatWasSeen(input.fields, todo) };
    case 'state':
      return { ...input, list, ...(todo.madeHere ? {} : { was: todo.state }) };
    case 'handoff':
      return { ...input, list, ...(todo.madeHere ? {} : { was: todo.assignee ? { kind: todo.assignee.kind, id: todo.assignee.id } : null }) };
    case 'place':
      return { ...input, list, above: input.above.slice(0, MOST_NEIGHBOURS), below: input.below.slice(0, MOST_NEIGHBOURS) };
    default:
      return { ...input, list };
  }
}

function listCalled(shown: ShownList[], key: string): ShownList {
  const list = shown.find((one) => one.key === key);
  if (!list) throw new Error(`The phone holds no list ${key}.`);
  return list;
}

function holding(shown: ShownList[], key: string): { list: string; todo: ShownTodo } {
  for (const list of shown) {
    const todo = findTodo(list.full, key);
    if (todo) return { list: list.key, todo };
  }
  throw unknownTodo(key);
}

const unknownTodo = (key: string) => new Error(`The phone holds no todo ${key}.`);

/**
 * Each field with what it held on screen, so Hatch can tell that somebody else
 * has changed it since. A todo made here has nothing Hatch could hold, and the
 * specification is not on the phone to be seen. The notes are, but nothing on the
 * phone edits them, so an edit of either says nothing of what was seen.
 */
function whatWasSeen(fields: EditInput, todo: ShownTodo): EditFields {
  const { title, description, specification, dueAt, askedBy, source, needsTicket, leftOutOfReport } = fields;
  const seen = !todo.madeHere;
  // A copy kept before this flag was sent holds none, so the person saw nothing to hold a change back against.
  const sawLeftOut = seen && todo.leftOutOfReport !== undefined;
  return {
    ...(title && { title: { ...(seen && { was: todo.title }), to: title.to } }),
    ...(description && { description: { to: description.to } }),
    ...(specification && { specification: { to: specification.to } }),
    ...(dueAt && { dueAt: { ...(seen && { was: todo.dueAt }), to: dueAt.to } }),
    ...(askedBy && { askedBy: { ...(seen && { was: todo.askedBy }), to: askedBy.to } }),
    ...(source && { source: { ...(seen && { was: todo.source }), to: source.to } }),
    // A flag is never a clash: Hatch ignores a `was` beside it.
    ...(needsTicket && { needsTicket: { to: needsTicket.to } }),
    // This one is checked like any field, so it says what it held.
    ...(leftOutOfReport && { leftOutOfReport: { ...(sawLeftOut && { was: todo.leftOutOfReport }), to: leftOutOfReport.to } }),
  };
}
