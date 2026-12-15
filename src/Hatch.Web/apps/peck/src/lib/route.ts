/** Where a path under `/peck/` goes. */
export type Route =
  | { kind: 'list'; key: string }
  | { kind: 'todo'; list: string; ref: string }
  | { kind: 'sort'; key: string }
  | { kind: 'report'; key: string }
  | { kind: 'meeting'; list: string }
  | { kind: 'meetingReview'; list: string }
  | { kind: 'focus'; list: string; ref?: string }
  | { kind: 'note' }
  | { kind: 'time' }
  | { kind: 'newSession' }
  | { kind: 'session'; id: string }
  | { kind: 'home' };

const LIST = /^\/peck\/lists\/([^/]+)\/?$/;
const TODO = /^\/peck\/lists\/([^/]+)\/todos\/([^/]+)\/?$/;
const SORT = /^\/peck\/lists\/([^/]+)\/sort\/?$/;
const REPORT = /^\/peck\/lists\/([^/]+)\/report\/?$/;
const MEETING_REVIEW = /^\/peck\/lists\/([^/]+)\/meeting\/review\/?$/;
const MEETING =/^\/peck\/lists\/([^/]+)\/meeting\/?$/;
const NOTE = /^\/peck\/note\/?$/;
const TIME = /^\/peck\/time\/?$/;
const NEW_SESSION = /^\/peck\/time\/new\/?$/;
const SESSION = /^\/peck\/time\/([^/]+)\/?$/;
const FOCUS = /^\/peck\/lists\/([^/]+)\/focus(?:\/([^/]+))?\/?$/;

function decoded(part: string): string {
  try {
    return decodeURIComponent(part);
  } catch {
    return part;
  }
}

/**
 * `pathname` to a route. `/peck/lists/{key}` (a trailing slash is fine) is
 * that list, `/peck/lists/{key}/todos/{ref}` is one of its todos, and
 * `/peck/lists/{key}/sort` is Sort, `/peck/lists/{key}/report` is the list's report, `/peck/lists/{key}/meeting` is the
 * list's meeting mode, `/peck/lists/{key}/meeting/review` is the review
 * that ends it, `/peck/lists/{key}/focus` is Focus on the
 * list's top todo and `/peck/lists/{key}/focus/{ref}` is Focus on that one,
 * each key or ref decoded, and `/peck/note` is the note form for the work session running, `/peck/time` is the Time page (the month is its query), `/peck/time/new` is the form that adds a session after the fact (its `?day=` is the day it opens on), `/peck/time/{id}` is one work session's page; `ref` is a
 * todo's own key, or, for one made on this phone and not yet sent, the id of
 * the `make` that made it (`lib/todoRef.ts#resolveTodo`). Anything else is home.
 */
export function routeOf(pathname: string): Route {
  if (NOTE.test(pathname)) return { kind: 'note' };
  if (TIME.test(pathname)) return { kind: 'time' };
  // Before the session pattern, which would read `new` as an id.
  if (NEW_SESSION.test(pathname)) return { kind: 'newSession' };
  const session = SESSION.exec(pathname);
  if (session) {
    const id = decoded(session[1]);
    return id === '' ? { kind: 'home' } : { kind: 'session', id };
  }

  const todo = TODO.exec(pathname);
  if (todo) {
    const list = decoded(todo[1]);
    const ref = decoded(todo[2]);
    return list === '' || ref === '' ? { kind: 'home' } : { kind: 'todo', list, ref };
  }

  const sort = SORT.exec(pathname);
  if (sort) {
    const key = decoded(sort[1]);
    return key === '' ? { kind: 'home' } : { kind: 'sort', key };
  }

  const report = REPORT.exec(pathname);
  if (report) {
    const key = decoded(report[1]);
    return key === '' ? { kind: 'home' } : { kind: 'report', key };
  }

  const review = MEETING_REVIEW.exec(pathname);
  if (review) {
    const list = decoded(review[1]);
    return list === '' ? { kind: 'home' } : { kind: 'meetingReview', list };
  }

  const meeting = MEETING.exec(pathname);
  if (meeting) {
    const list = decoded(meeting[1]);
    return list === '' ? { kind: 'home' } : { kind: 'meeting', list };
  }

  const focus = FOCUS.exec(pathname);
  if (focus) {
    const list = decoded(focus[1]);
    if (list === '') return { kind: 'home' };
    if (focus[2] === undefined) return { kind: 'focus', list };
    const ref = decoded(focus[2]);
    return ref === '' ? { kind: 'home' } : { kind: 'focus', list, ref };
  }

  const match = LIST.exec(pathname);
  if (!match) return { kind: 'home' };

  const key = decoded(match[1]);
  return key === '' ? { kind: 'home' } : { kind: 'list', key };
}

/** The address of one todo of one list, both encoded. */
export function todoPath(list: string, ref: string): string {
  return `/peck/lists/${encodeURIComponent(list)}/todos/${encodeURIComponent(ref)}`;
}

/** The address of one list, encoded. */
export function listPath(key: string): string {
  return `/peck/lists/${encodeURIComponent(key)}`;
}

/** The address of a list's Sort, encoded. */
export function sortPath(key: string): string {
  return `/peck/lists/${encodeURIComponent(key)}/sort`;
}

/** The address of a list's report, encoded. The days it covers are its query: see `reportPeriod.ts`. */
export function reportPath(key: string): string {
  return `/peck/lists/${encodeURIComponent(key)}/report`;
}

/** The address of Focus on a list's top todo, or, given `ref`, on that todo; both encoded. */
export function focusPath(list: string, ref?: string): string {
  const base = `/peck/lists/${encodeURIComponent(list)}/focus`;
  return ref === undefined ? base : `${base}/${encodeURIComponent(ref)}`;
}

/** The address of a list's meeting mode, encoded. */
export function meetingPath(list: string): string {
  return `/peck/lists/${encodeURIComponent(list)}/meeting`;
}

/** The address of the review that ends a list's meeting, encoded. */
export function meetingReviewPath(list: string): string {
  return `${meetingPath(list)}/review`;
}

/** The address of the note form: what the person just did, for the work session running. */
export function notePath(): string {
  return '/peck/note';
}

/**
 * The address of the Time page: the work sessions of a month, `2026-11` (this month where none is given). The list is
 * the default and is written with no `view`, so every address written before the calendar is unchanged; the calendar
 * adds `view=calendar`. `day` (`2026-11-05`) is the day the list opens at.
 */
export function timePath(month?: string, options: { view?: 'calendar'; day?: string } = {}): string {
  const query = [month === undefined ? null : `month=${month}`, options.view === 'calendar' ? 'view=calendar' : null, options.day === undefined ? null : `day=${options.day}`].filter(
    (part) => part !== null,
  );
  return query.length === 0 ? '/peck/time' : `/peck/time?${query.join('&')}`;
}

/** The address of one work session's page, the id encoded. */
export function sessionPath(id: string): string {
  return `/peck/time/${encodeURIComponent(id)}`;
}

/** The address of the form that adds a session after the fact; `day` (`2026-11-05`) is the day it opens on, today where none is given. */
export function newSessionPath(day?: string): string {
  return day === undefined ? '/peck/time/new' : `/peck/time/new?day=${day}`;
}
