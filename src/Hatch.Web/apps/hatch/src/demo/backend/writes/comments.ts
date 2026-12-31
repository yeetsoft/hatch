/* A comment on an issue's thread. Only a plain note: a question, an answer, a
   message to a session or a draft each has rules the demo does not keep. */

import type { Comment } from '../../../types';
import { badRequest, json, NOT_DONE, refuse, write, type Route } from '../router';
import { asRecord, textField } from './body';
import { addEvent, nowIso, withIssue } from './shared';

export const routes: Route[] = [
  write(
    'POST',
    '/api/issues/:key/comments',
    withIssue((issue, { state, body }) => {
      const kind = textField(body, 'kind') ?? '';
      const record = asRecord(body);
      if (kind !== '' || record?.answersId !== undefined || record?.options !== undefined) return refuse(NOT_DONE);

      const text = textField(body, 'body') ?? '';
      if (text.trim() === '') return badRequest('a comment needs something in it');

      const ids = [
        ...Object.values(state.comments).flatMap((list) => list.map((comment) => comment.id)),
        ...state.questions.map((question) => question.id),
      ];
      const now = nowIso();
      const comment: Comment = {
        id: ids.reduce((top, id) => Math.max(top, id), 0) + 1,
        author: state.me.name,
        body: text,
        kind: '',
        answersId: null,
        options: null,
        createdAt: now,
        deliveredAt: null,
        deliveredTo: null,
        level: null,
        answeredAfter: false,
        authorKind: 'person',
        askedAgain: null,
      };
      state.comments[issue.key] = [...(state.comments[issue.key] ?? []), comment];
      addEvent(state, issue.key, 'commented', null, now);
      return json(comment, 201);
    }),
  ),
];
