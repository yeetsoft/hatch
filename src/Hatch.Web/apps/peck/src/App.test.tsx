import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Marker, PeckMe, ShownList, Stranger } from './keep';
import type { MeetingState } from './lib/useMeeting';
import type { ShownListsState } from './lib/useShownLists';

/**
 * There is no DOM here to render into, and no second window either. `useState`
 * and `useSyncExternalStore` are stood in for with a value a test sets first,
 * since they would otherwise read the real `keep`; `useEffect` is dropped,
 * since the redirect it drives is `afterSignedOut`'s own test, not this one.
 * `useState` is asked for `me`, and for whether the launch has looked for a
 * stretch (a boolean, true unless a test says it has not); the phone's lists are
 * `useShownLists`, stood in for below.
 */
let controlled: { me: PeckMe; marker: Marker; stranger?: Stranger | null; shown?: ShownListsState; running?: MeetingState; looked?: boolean; clockedIn?: boolean } = {
  me: { kind: 'loading' },
  marker: 'none',
};

vi.mock('react', async () => {
  const actual = await vi.importActual<typeof import('react')>('react');
  return {
    ...actual,
    useState: (initial: unknown) => (initial === false ? [controlled.looked ?? true, vi.fn()] : [controlled.me, vi.fn()]),
    useEffect: () => {},
    useSyncExternalStore: () => controlled.marker,
  };
});

// The strip is its own test, and would read these stand-ins as its own state.
vi.mock('./components/StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));
vi.mock('./components/StrangerBlock', () => ({ StrangerBlock: () => 'the stranger block' }));
vi.mock('./lib/useShownLists', () => ({ useShownLists: () => controlled.shown ?? { ready: false } }));
vi.mock('./lib/useMeeting', () => ({ useMeeting: () => controlled.running ?? { ready: true, meeting: undefined } }));
vi.mock('./lib/useStranger', () => ({ useStranger: () => controlled.stranger ?? null }));

// The avatar's button is its own test too, for the same reason.
vi.mock('./components/AvatarButton', () => ({ AvatarButton: ({ name }: { name: string }) => `the avatar of ${name}` }));

// The bar and the card are their own tests, and read the phone's own session. Stood in for by a line a test turns on,
// since the routes' own answers are read whole elsewhere in this file.
vi.mock('./components/ClockedInBar', () => ({ ClockedInBar: () => (controlled.clockedIn ? 'the clocked-in bar|' : '') }));
vi.mock('./components/SessionEndedCard', () => ({ SessionEndedCard: () => '' }));
vi.mock('./components/ClockInButton', () => ({ ClockInButton: () => 'the clock in button' }));

// The new list button holds its own state, which the stand-in for `useState` would answer for.
vi.mock('./components/NewListButton', () => ({ NewListButton: () => 'the new list button' }));

// The list screen is HA-3022's own, read here only as "App drew it, or didn't".
vi.mock('./components/ListScreen', () => ({ ListScreen: ({ listKey }: { listKey: string }) => `the list screen for ${listKey}` }));

// The todo page is HA-3028's own, read the same way; this hook has no `useState`/`useSyncExternalStore` stand-in
// above, so it is mocked whole, computing the real route fresh from `location` each time it is asked.
vi.mock('./components/TodoPage', () => ({ TodoPage: ({ list, todoRef }: { list: string; todoRef: string }) => `the todo page for ${list}/${todoRef}` }));

// Meeting mode is HA-3006's own, read the same way.
vi.mock('./components/MeetingScreen', () => ({ MeetingScreen: ({ listKey }: { listKey: string }) => `the meeting screen for ${listKey}` }));
// The meeting's review and the report are their own, read the same way.
vi.mock('./components/MeetingReview', () => ({ MeetingReview: ({ listKey }: { listKey: string }) => `the meeting review for ${listKey}` }));
vi.mock('./components/ReportScreen', () => ({ ReportScreen: ({ listKey }: { listKey: string }) => `the report for ${listKey}` }));
// Sort is HA-3027's own, read the same way.
vi.mock('./components/SortScreen', () => ({ SortScreen: ({ listKey }: { listKey: string }) => `the sort screen for ${listKey}` }));
// Focus is HA-3034's own, read the same way.
vi.mock('./components/FocusScreen', () => ({
  FocusScreen: ({ list, todoRef }: { list: string; todoRef?: string }) => `the focus screen for ${list}${todoRef === undefined ? '' : `/${todoRef}`}`,
}));
// The note form is its own test, read the same way.
vi.mock('./components/NoteScreen', () => ({ NoteScreen: () => 'the note form' }));
// The stand-in above answers every `useSyncExternalStore` with the marker, which would read as installed.
// Whether Peck is installed is `HatchEntry`'s own test.
vi.mock('./lib/useStandalone', () => ({ useStandalone: () => false }));

// The Time page is its own test, read the same way.
vi.mock('./components/TimeScreen', () => ({ TimeScreen: () => 'the time page' }));
vi.mock('./lib/useRoute', async () => {
  const { routeOf } = await import('./lib/route');
  return { useRoute: () => routeOf(location.pathname) };
});

const location = { pathname: '/peck/', search: '', replace: vi.fn() };
vi.stubGlobal('location', location);

const { App } = await import('./App');

const markup = () => renderToStaticMarkup(App());

describe('<App>', () => {
  it('draws the plain page for a marker, with no avatar and a sign-in link', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };

    const html = markup();

    expect(html).toContain('Signed out');
    expect(html).toContain('Sign in when you have signal.');
    expect(html).toContain('href="/auth/');
    expect(html).not.toContain('the avatar of');
    expect(html).not.toContain('This Hatch has Peck.');
    expect(html).not.toContain('the status strip');
  });

  it('draws the plain page the same way once Hatch has been told', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'done' };

    expect(markup()).toContain('Signed out');
  });

  it('draws the usual page, with an avatar, where there is no marker', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none' };

    const html = markup();

    expect(html).toContain('This Hatch has Peck.');
    expect(html).toContain('the avatar of Mary');
    expect(html).toContain('the status strip');
    expect(html).not.toContain('Signed out');
  });

  it('offers sign in, and keeps the strip, where Hatch refused and the phone holds a copy', () => {
    controlled = { me: { kind: 'refused' }, marker: 'none' };

    const html = markup();

    expect(html).toContain('href="/auth/');
    expect(html).toContain('the status strip');
    expect(html).not.toContain('Signed out');
  });

  it('draws the block, and not the usual page, where the phone holds another person’s lists', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger };

    const html = markup();

    expect(html).toContain('the stranger block');
    expect(html).not.toContain('This Hatch has Peck.');
    // The avatar's own sign out would clear the first person's lists; the block's two choices are the only ways out.
    expect(html).not.toContain('the avatar of');
  });

  it('still offers plain sign in with no marker and nobody named', () => {
    controlled = { me: { kind: 'signed-out' }, marker: 'none' };

    const html = markup();

    expect(html).toContain('href="/auth/');
    expect(html).not.toContain('Signed out');
  });

  it('says the person is in no list, once the phone has looked and holds none', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists: [], last: undefined } };

    const html = markup();

    expect(html).toContain('This Hatch has Peck.');
    expect(html).toContain('You&#x27;re not in a list yet.');
    expect(html).toContain('the new list button');
    expect(html).toContain('the avatar of Mary');
  });

  it('offers Time to a person in no list, beside Clock in', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists: [], last: undefined } };

    const html = markup();

    expect(html).toContain('the clock in button');
    expect(html).toMatch(/<a class="peck-button peck-button--quiet" href="\/peck\/time">Time<\/a>/);
  });

  it('does not say the person is in no list before the phone has looked', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: false } };

    const html = markup();

    expect(html).not.toContain('not in a list yet');
    expect(html).not.toContain('the new list button');
  });

  it('carries the Hatch link after the Peck mark and before the name, whatever the sign-in state', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    const states: Array<typeof controlled> = [
      { me: { kind: 'named', name: 'Mary' }, marker: 'owed' },
      { me: { kind: 'named', name: 'Mary' }, marker: 'none' },
      { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger },
      { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists: [], last: undefined } },
    ];

    for (const state of states) {
      controlled = state;
      const html = markup();

      const peckMark = html.indexOf('class="peck-mark"');
      const hatchLink = html.indexOf('class="peck-hatch-entry"');
      const name = html.indexOf('<h1>Peck</h1>');
      expect(html).toContain('href="/" class="peck-hatch-entry" aria-label="Hatch" title="Hatch"');
      expect(peckMark).toBeGreaterThanOrEqual(0);
      expect(hatchLink).toBeGreaterThan(peckMark);
      expect(name).toBeGreaterThan(hatchLink);
    }
  });
});

describe('<App> at /peck/ with lists on the phone', () => {
  const held = (key: string, name: string) => ({ key, full: { name } }) as unknown as ShownList;
  const lists = [held('B', 'Zebra'), held('A', 'Apple')];

  it('opens the first list by name where none was used', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists, last: undefined } };

    expect(markup()).toBe('the list screen for A');
  });

  it('opens the last list used', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists, last: 'B' } };

    expect(markup()).toBe('the list screen for B');
  });

  it('ignores a last list the phone no longer holds', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists, last: 'GONE' } };

    expect(markup()).toBe('the list screen for A');
  });

  it('opens it with no signal and nothing known of the person, since it waits on the phone alone', () => {
    controlled = { me: { kind: 'error' }, marker: 'none', shown: { ready: true, lists, last: 'B' } };

    expect(markup()).toBe('the list screen for B');
  });

  it('draws no list before the phone has answered', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: false } };

    expect(markup()).not.toContain('the list screen');
  });

  it('keeps the signed-out page and the stranger block over a list', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed', shown: { ready: true, lists, last: 'B' } };
    expect(markup()).toContain('Signed out');

    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger, shown: { ready: true, lists, last: 'B' } };
    expect(markup()).toContain('the stranger block');
    expect(markup()).not.toContain('the list screen');
  });
});

describe('<App> at /peck/ with a meeting running', () => {
  const held = (key: string, name: string) => ({ key, full: { name } }) as unknown as ShownList;
  const lists = [held('B', 'Zebra'), held('A', 'Apple')];
  const running = (list: string): MeetingState => ({ ready: true, meeting: { list, name: 'Weekly', startedAt: 0, people: [], asking: null, notes: [] } });

  it('opens the meeting, not the list used last', () => {
    controlled = { me: { kind: 'error' }, marker: 'none', shown: { ready: true, lists, last: 'B' }, running: running('A') };

    expect(markup()).toBe('the meeting screen for A');
  });

  it('draws nothing of a list until it is known whether a meeting runs', () => {
    controlled = { me: { kind: 'error' }, marker: 'none', shown: { ready: true, lists, last: 'B' }, running: { ready: false } };

    expect(markup()).not.toContain('the list screen');
    expect(markup()).not.toContain('the meeting screen');
  });

  it('opens the list where the meeting’s list is no longer on the phone', () => {
    controlled = { me: { kind: 'error' }, marker: 'none', shown: { ready: true, lists, last: 'B' }, running: running('GONE') };

    expect(markup()).toBe('the list screen for B');
  });

  it('keeps the signed-out page and the stranger block over a meeting', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed', shown: { ready: true, lists, last: 'B' }, running: running('A') };
    expect(markup()).toContain('Signed out');

    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger, shown: { ready: true, lists, last: 'B' }, running: running('A') };
    expect(markup()).toContain('the stranger block');
    expect(markup()).not.toContain('the meeting screen');
  });
});

describe('<App> on a meeting route', () => {
  afterEach(() => {
    location.pathname = '/peck/';
  });

  it('draws the meeting screen, whatever `me` is', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/lists/FERN/meeting';

    expect(markup()).toBe('the meeting screen for FERN');
  });

  it('keeps the plain signed-out page once the marker is set', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };
    location.pathname = '/peck/lists/FERN/meeting';

    expect(markup()).toContain('Signed out');
    expect(markup()).not.toContain('the meeting screen');
  });
});

describe('<App> at /peck/ before the launch has looked for a stretch', () => {
  const held = (key: string, name: string) => ({ key, full: { name } }) as unknown as ShownList;

  it('draws nothing, so the list is never drawn first and then left', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists: [held('A', 'Apple')], last: undefined }, looked: false };

    expect(markup()).toBe('');
  });

  it('does not wait where the lists are not read yet, or the page is the signed-out one', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: false }, looked: false };
    expect(markup()).toContain('This Hatch has Peck.');

    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed', shown: { ready: true, lists: [held('A', 'Apple')], last: undefined }, looked: false };
    expect(markup()).toContain('Signed out');
  });
});

describe('<App> on a list route', () => {
  afterEach(() => {
    location.pathname = '/peck/';
  });

  it('draws the list screen, whatever `me` is, where there is no marker and no stranger', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/lists/FERN';

    const html = markup();

    expect(html).toBe('the list screen for FERN');
  });

  it('keeps the plain signed-out page on a list route once the marker is set', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };
    location.pathname = '/peck/lists/FERN';

    const html = markup();

    expect(html).toContain('Signed out');
    expect(html).not.toContain('the list screen');
  });

  it('keeps the stranger block on a list route', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger };
    location.pathname = '/peck/lists/FERN';

    const html = markup();

    expect(html).toContain('the stranger block');
    expect(html).not.toContain('the list screen');
  });

  it('draws the home page for a route that is not a list, as before', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none' };
    location.pathname = '/peck/';

    expect(markup()).toContain('This Hatch has Peck.');
  });
});

describe('<App> on a todo route', () => {
  afterEach(() => {
    location.pathname = '/peck/';
  });

  it('draws the todo page, whatever `me` is, where there is no marker and no stranger', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/lists/FERN/todos/TODO-3';

    expect(markup()).toBe('the todo page for FERN/TODO-3');
  });

  it('keeps the plain signed-out page on a todo route once the marker is set', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };
    location.pathname = '/peck/lists/FERN/todos/TODO-3';

    const html = markup();

    expect(html).toContain('Signed out');
    expect(html).not.toContain('the todo page');
  });

  it('keeps the stranger block on a todo route', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger };
    location.pathname = '/peck/lists/FERN/todos/TODO-3';

    const html = markup();

    expect(html).toContain('the stranger block');
    expect(html).not.toContain('the todo page');
  });
});

describe('<App> on a sort route', () => {
  afterEach(() => {
    location.pathname = '/peck/';
  });

  it('draws the sort screen, whatever `me` is, where there is no marker and no stranger', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/lists/FERN/sort';

    expect(markup()).toBe('the sort screen for FERN');
  });

  it('keeps the plain signed-out page on a sort route once the marker is set', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };
    location.pathname = '/peck/lists/FERN/sort';

    const html = markup();

    expect(html).toContain('Signed out');
    expect(html).not.toContain('the sort screen');
  });

  it('keeps the stranger block on a sort route', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger };
    location.pathname = '/peck/lists/FERN/sort';

    const html = markup();

    expect(html).toContain('the stranger block');
    expect(html).not.toContain('the sort screen');
  });
});

describe('<App> on a focus route', () => {
  afterEach(() => {
    location.pathname = '/peck/';
  });

  it('draws focus on the list’s top todo for the bare address, whatever `me` is', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/lists/FERN/focus';

    expect(markup()).toBe('the focus screen for FERN');
  });

  it('draws focus on that todo for the address that names one', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/lists/FERN/focus/TODO-3';

    expect(markup()).toBe('the focus screen for FERN/TODO-3');
  });

  it('keeps the plain signed-out page on a focus route once the marker is set', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };
    location.pathname = '/peck/lists/FERN/focus';

    const html = markup();

    expect(html).toContain('Signed out');
    expect(html).not.toContain('the focus screen');
  });

  it('keeps the stranger block on a focus route', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger };
    location.pathname = '/peck/lists/FERN/focus/TODO-3';

    const html = markup();

    expect(html).toContain('the stranger block');
    expect(html).not.toContain('the focus screen');
  });
});

describe('<App> on the note route', () => {
  afterEach(() => {
    location.pathname = '/peck/';
  });

  it('draws the note form for /peck/note, whatever `me` is', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/note';

    expect(markup()).toBe('the note form');
  });

  it('keeps the plain signed-out page once the marker is set', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };
    location.pathname = '/peck/note';

    const html = markup();

    expect(html).toContain('Signed out');
    expect(html).not.toContain('the note form');
  });

  it('keeps the stranger block', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger };
    location.pathname = '/peck/note';

    const html = markup();

    expect(html).toContain('the stranger block');
    expect(html).not.toContain('the note form');
  });
});

describe('<App> on the time route', () => {
  afterEach(() => {
    location.pathname = '/peck/';
  });

  it('draws the Time page for /peck/time, whatever `me` is', () => {
    controlled = { me: { kind: 'error' }, marker: 'none' };
    location.pathname = '/peck/time';

    expect(markup()).toBe('the time page');
  });

  it('keeps the plain signed-out page once the marker is set', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'owed' };
    location.pathname = '/peck/time';

    const html = markup();

    expect(html).toContain('Signed out');
    expect(html).not.toContain('the time page');
  });

  it('keeps the stranger block', () => {
    const stranger: Stranger = { owner: { kind: 'person', name: 'Mary' }, now: { kind: 'person', name: 'Susan' }, unsent: 2 };
    controlled = { me: { kind: 'named', name: 'Susan' }, marker: 'none', stranger };
    location.pathname = '/peck/time';

    const html = markup();

    expect(html).toContain('the stranger block');
    expect(html).not.toContain('the time page');
  });
});

describe('<App> with the person clocked in', () => {
  const held = (key: string) => ({ key, full: { name: key } }) as unknown as ShownList;
  const lists = [held('A'), held('B')];
  const running = (list: string): MeetingState => ({ ready: true, meeting: { list, name: 'Weekly', startedAt: 0, people: [], asking: null, notes: [] } });
  const bar = 'the clocked-in bar|';

  afterEach(() => {
    location.pathname = '/peck/';
  });

  it.each([
    ['a list', '/peck/lists/FERN', 'the list screen for FERN'],
    ['a todo’s page', '/peck/lists/FERN/todos/TODO-3', 'the todo page for FERN/TODO-3'],
    ['Sort', '/peck/lists/FERN/sort', 'the sort screen for FERN'],
    ['the report', '/peck/lists/FERN/report', 'the report for FERN'],
    ['Focus', '/peck/lists/FERN/focus', 'the focus screen for FERN'],
    ['the note form', '/peck/note', 'the note form'],
    ['the meeting’s review', '/peck/lists/FERN/meeting/review', 'the meeting review for FERN'],
    ['meeting mode', '/peck/lists/FERN/meeting', 'the meeting screen for FERN'],
  ])('draws the bar over %s', (_name, path, screen) => {
    controlled = { me: { kind: 'error' }, marker: 'none', clockedIn: true };
    location.pathname = path;

    expect(markup()).toBe(`${bar}${screen}`);
  });

  it('draws the bar over the meeting that `/peck/` opens', () => {
    controlled = { me: { kind: 'error' }, marker: 'none', shown: { ready: true, lists, last: 'B' }, running: running('A'), clockedIn: true };

    expect(markup()).toBe(`${bar}the meeting screen for A`);
  });

  it('draws the bar over the list `/peck/` opens', () => {
    controlled = { me: { kind: 'error' }, marker: 'none', shown: { ready: true, lists, last: 'B' }, clockedIn: true };

    expect(markup()).toBe(`${bar}the list screen for B`);
  });

  it('draws the bar over the screen of a person in no list, with Clock in beside New list', () => {
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', shown: { ready: true, lists: [], last: undefined }, clockedIn: true };

    const html = markup();

    expect(html.startsWith(bar)).toBe(true);
    expect(html).toContain('the new list button');
    expect(html).toContain('the clock in button');
  });
});
