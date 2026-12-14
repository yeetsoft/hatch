import { describe, expect, it } from 'vitest';
import { focusPath, listPath, meetingPath, meetingReviewPath, newSessionPath, notePath, reportPath, routeOf, sessionPath, sortPath, timePath, todoPath } from './route';

describe('routeOf', () => {
  it('is a list route for /peck/lists/{key}', () => {
    expect(routeOf('/peck/lists/FERN')).toEqual({ kind: 'list', key: 'FERN' });
  });

  it('takes a trailing slash', () => {
    expect(routeOf('/peck/lists/FERN/')).toEqual({ kind: 'list', key: 'FERN' });
  });

  it('decodes the key', () => {
    expect(routeOf('/peck/lists/F%20E')).toEqual({ kind: 'list', key: 'F E' });
  });

  it('keeps a key it cannot decode, rather than fail the whole route', () => {
    expect(routeOf('/peck/lists/%E0')).toEqual({ kind: 'list', key: '%E0' });
  });

  it('is home for the plain address', () => {
    expect(routeOf('/peck/')).toEqual({ kind: 'home' });
    expect(routeOf('/peck')).toEqual({ kind: 'home' });
  });

  it('is a todo route for /peck/lists/{key}/todos/{ref}', () => {
    expect(routeOf('/peck/lists/FERN/todos/TODO-3')).toEqual({ kind: 'todo', list: 'FERN', ref: 'TODO-3' });
  });

  it('takes a trailing slash on a todo route too', () => {
    expect(routeOf('/peck/lists/FERN/todos/TODO-3/')).toEqual({ kind: 'todo', list: 'FERN', ref: 'TODO-3' });
  });

  it('decodes both parts of a todo route', () => {
    expect(routeOf('/peck/lists/F%20E/todos/a%20id')).toEqual({ kind: 'todo', list: 'F E', ref: 'a id' });
  });

  it('is home for a todo route with either part empty', () => {
    expect(routeOf('/peck/lists//todos/TODO-3')).toEqual({ kind: 'home' });
    expect(routeOf('/peck/lists/FERN/todos/')).toEqual({ kind: 'home' });
  });

  it('is home for a path deeper than a todo', () => {
    expect(routeOf('/peck/lists/FERN/todos/TODO-3/comments')).toEqual({ kind: 'home' });
  });

  it('is home for an empty key', () => {
    expect(routeOf('/peck/lists/')).toEqual({ kind: 'home' });
  });

  it('is home for a path outside Peck', () => {
    expect(routeOf('/other/lists/FERN')).toEqual({ kind: 'home' });
  });

  it('is a sort route for /peck/lists/{key}/sort', () => {
    expect(routeOf('/peck/lists/FERN/sort')).toEqual({ kind: 'sort', key: 'FERN' });
  });

  it('takes a trailing slash on a sort route too', () => {
    expect(routeOf('/peck/lists/FERN/sort/')).toEqual({ kind: 'sort', key: 'FERN' });
  });

  it('decodes the key of a sort route', () => {
    expect(routeOf('/peck/lists/F%20E/sort')).toEqual({ kind: 'sort', key: 'F E' });
  });

  it('is home for a sort route with an empty key', () => {
    expect(routeOf('/peck/lists//sort')).toEqual({ kind: 'home' });
  });
});

describe('todoPath', () => {
  it('names the list and the ref, each encoded', () => {
    expect(todoPath('F E', 'a id')).toBe('/peck/lists/F%20E/todos/a%20id');
  });
});

describe('listPath', () => {
  it('names the list, encoded', () => {
    expect(listPath('F E')).toBe('/peck/lists/F%20E');
  });
});

describe('a meeting route', () => {
  it('is a meeting route for /peck/lists/{key}/meeting, with or without a trailing slash', () => {
    expect(routeOf('/peck/lists/FERN/meeting')).toEqual({ kind: 'meeting', list: 'FERN' });
    expect(routeOf('/peck/lists/FERN/meeting/')).toEqual({ kind: 'meeting', list: 'FERN' });
  });

  it('decodes the key', () => {
    expect(routeOf('/peck/lists/F%20E/meeting')).toEqual({ kind: 'meeting', list: 'F E' });
  });

  it('is home for an empty key, and for anything after meeting', () => {
    expect(routeOf('/peck/lists//meeting')).toEqual({ kind: 'home' });
    expect(routeOf('/peck/lists/FERN/meeting/extra')).toEqual({ kind: 'home' });
  });
});

describe('meetingPath', () => {
  it('encodes the key', () => {
    expect(meetingPath('FERN')).toBe('/peck/lists/FERN/meeting');
    expect(meetingPath('F E/1')).toBe('/peck/lists/F%20E%2F1/meeting');
    expect(routeOf(meetingPath('F E/1'))).toEqual({ kind: 'meeting', list: 'F E/1' });
  });
});

describe('sortPath', () => {
  it('names the list, encoded', () => {
    expect(sortPath('F E')).toBe('/peck/lists/F%20E/sort');
  });
});

describe('routeOf for focus', () => {
  it('is the top todo for /peck/lists/{key}/focus, with no ref', () => {
    expect(routeOf('/peck/lists/FERN/focus')).toEqual({ kind: 'focus', list: 'FERN' });
    expect(routeOf('/peck/lists/FERN/focus/')).toEqual({ kind: 'focus', list: 'FERN' });
  });

  it('is that todo for /peck/lists/{key}/focus/{ref}, both decoded', () => {
    expect(routeOf('/peck/lists/FERN/focus/TODO-3')).toEqual({ kind: 'focus', list: 'FERN', ref: 'TODO-3' });
    expect(routeOf('/peck/lists/FERN/focus/TODO-3/')).toEqual({ kind: 'focus', list: 'FERN', ref: 'TODO-3' });
    expect(routeOf('/peck/lists/F%20E/focus/a%20id')).toEqual({ kind: 'focus', list: 'F E', ref: 'a id' });
  });

  it('is home for an empty key, and for a path deeper than a todo', () => {
    expect(routeOf('/peck/lists//focus')).toEqual({ kind: 'home' });
    expect(routeOf('/peck/lists/FERN/focus/TODO-3/more')).toEqual({ kind: 'home' });
  });
});

describe('focusPath', () => {
  it('names the list alone, encoded', () => {
    expect(focusPath('F E')).toBe('/peck/lists/F%20E/focus');
  });

  it('names the list and the ref, each encoded', () => {
    expect(focusPath('F E', 'a id')).toBe('/peck/lists/F%20E/focus/a%20id');
  });
});

describe('the meeting review route', () => {
  it('is the review for /peck/lists/{key}/meeting/review, with or without a trailing slash', () => {
    expect(routeOf('/peck/lists/FERN/meeting/review')).toEqual({ kind: 'meetingReview', list: 'FERN' });
    expect(routeOf('/peck/lists/FERN/meeting/review/')).toEqual({ kind: 'meetingReview', list: 'FERN' });
  });

  it('decodes the key, and is home for an empty one or for anything after review', () => {
    expect(routeOf('/peck/lists/F%20E/meeting/review')).toEqual({ kind: 'meetingReview', list: 'F E' });
    expect(routeOf('/peck/lists//meeting/review')).toEqual({ kind: 'home' });
    expect(routeOf('/peck/lists/FERN/meeting/review/extra')).toEqual({ kind: 'home' });
  });

  it('leaves the meeting itself where it was', () => {
    expect(routeOf('/peck/lists/FERN/meeting')).toEqual({ kind: 'meeting', list: 'FERN' });
  });
});

describe('meetingReviewPath', () => {
  it('encodes the key and round-trips', () => {
    expect(meetingReviewPath('F E/1')).toBe('/peck/lists/F%20E%2F1/meeting/review');
    expect(routeOf(meetingReviewPath('F E/1'))).toEqual({ kind: 'meetingReview', list: 'F E/1' });
  });
});

describe('the report', () => {
  it('is a list’s report route, and reportPath writes it', () => {
    expect(routeOf('/peck/lists/FERN/report')).toEqual({ kind: 'report', key: 'FERN' });
    expect(routeOf('/peck/lists/FERN/report/')).toEqual({ kind: 'report', key: 'FERN' });
    expect(routeOf(reportPath('F E'))).toEqual({ kind: 'report', key: 'F E' });
  });
});

describe('the note form', () => {
  it('is /peck/note, with or without a trailing slash, and notePath writes it', () => {
    expect(routeOf('/peck/note')).toEqual({ kind: 'note' });
    expect(routeOf('/peck/note/')).toEqual({ kind: 'note' });
    expect(routeOf(notePath())).toEqual({ kind: 'note' });
  });

  it('is not a longer address that starts the same', () => {
    expect(routeOf('/peck/note/more')).toEqual({ kind: 'home' });
    expect(routeOf('/peck/notes')).toEqual({ kind: 'home' });
  });
});

describe('the Time page', () => {
  it('is /peck/time, with or without a trailing slash, and timePath writes it', () => {
    expect(routeOf('/peck/time')).toEqual({ kind: 'time' });
    expect(routeOf('/peck/time/')).toEqual({ kind: 'time' });
    expect(routeOf(timePath())).toEqual({ kind: 'time' });
  });

  it('writes the month into the address, which is a query and so no part of the route', () => {
    expect(timePath('2026-11')).toBe('/peck/time?month=2026-11');
    expect(routeOf('/peck/time')).toEqual({ kind: 'time' });
  });

  it('writes the list with no view, so an address in use before the calendar is unchanged, and the calendar with one', () => {
    expect(timePath('2026-11', {})).toBe('/peck/time?month=2026-11');
    expect(timePath('2026-11', { view: 'calendar' })).toBe('/peck/time?month=2026-11&view=calendar');
  });

  it('writes the day the list opens at after the month', () => {
    expect(timePath('2026-11', { day: '2026-11-05' })).toBe('/peck/time?month=2026-11&day=2026-11-05');
    expect(timePath('2026-11', { view: 'calendar', day: '2026-11-05' })).toBe('/peck/time?month=2026-11&view=calendar&day=2026-11-05');
    expect(routeOf('/peck/time')).toEqual({ kind: 'time' });
  });

  it('is not a longer address that starts the same', () => {
    expect(routeOf('/peck/time/a/b')).toEqual({ kind: 'home' });
    expect(routeOf('/peck/times')).toEqual({ kind: 'home' });
  });
});

describe('a work session\'s page', () => {
  it('is /peck/time/{id}, with or without a trailing slash, and sessionPath writes it', () => {
    expect(routeOf('/peck/time/ws-1')).toEqual({ kind: 'session', id: 'ws-1' });
    expect(routeOf('/peck/time/ws-1/')).toEqual({ kind: 'session', id: 'ws-1' });
    expect(routeOf(sessionPath('ws-1'))).toEqual({ kind: 'session', id: 'ws-1' });
  });

  it('encodes the id, and reads it back', () => {
    expect(sessionPath('a b/c')).toBe('/peck/time/a%20b%2Fc');
    expect(routeOf('/peck/time/a%20b')).toEqual({ kind: 'session', id: 'a b' });
  });

  it('leaves the Time page its own address', () => {
    expect(routeOf('/peck/time')).toEqual({ kind: 'time' });
  });
});

describe('the form that adds a session', () => {
  it('is /peck/time/new, read before the session pattern would take `new` for an id', () => {
    expect(routeOf('/peck/time/new')).toEqual({ kind: 'newSession' });
    expect(routeOf('/peck/time/new/')).toEqual({ kind: 'newSession' });
    expect(routeOf(newSessionPath().split('?')[0])).toEqual({ kind: 'newSession' });
  });

  it('writes the day it opens on as its query', () => {
    expect(newSessionPath()).toBe('/peck/time/new');
    expect(newSessionPath('2026-11-05')).toBe('/peck/time/new?day=2026-11-05');
  });

  it('leaves a session whose id merely starts with new its own page', () => {
    expect(routeOf('/peck/time/newer')).toEqual({ kind: 'session', id: 'newer' });
  });
});
