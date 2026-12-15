/* Pull in: a to-do on a list, tied to the issue it was pulled from. */

import type { Issue, LinkedTodo } from '../../../types';
import { blankIssue } from '../../sample/build';
import { badRequest, json, notFound, write, type Route } from '../router';
import { columnsOf } from '../reads/columns';
import { textField } from './body';
import { issueOf, nowIso, numberOf } from './shared';

export const routes: Route[] = [
  write('POST', '/api/lists/:listKey/todos', ({ params, state, body }) => {
    const list = state.lists.find((candidate) => candidate.key === params.listKey);
    if (list === undefined) return notFound(`There is no list ${params.listKey}.`);

    const title = (textField(body, 'title') ?? '').trim();
    if (title === '') return badRequest('a todo needs a title');
    const filedFromKey = textField(body, 'filedFromKey') ?? '';
    const from = filedFromKey === '' ? undefined : issueOf(state, filedFromKey);
    if (filedFromKey !== '' && from === undefined) return badRequest(`there is no issue ${filedFromKey}`);

    const number = state.todos.filter((todo) => todo.listKey === list.key).reduce((top, todo) => Math.max(top, numberOf(todo.key)), 0) + 1;
    const todo: LinkedTodo = {
      key: `${list.key}-${number}`,
      title,
      state: 'open',
      listKey: list.key,
      listName: list.name,
      links: from === undefined ? [] : ['pulled-in'],
    };
    state.todos.push(todo);
    if (from !== undefined) from.todos = [...(from.todos ?? []), todo];

    const now = nowIso();
    const made: Issue = blankIssue({
      key: todo.key,
      type: 'task',
      title,
      statusId: columnsOf(state)[0]?.id ?? 0,
      filedFromKey: from?.key ?? null,
      createdBy: state.me.name,
      createdAt: now,
      updatedAt: now,
    });
    return json(made, 201);
  }),
];
