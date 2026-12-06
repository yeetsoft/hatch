import { renderToStaticMarkup } from 'react-dom/server';
import { afterEach, describe, expect, it, vi } from 'vitest';
import type { Marker, PeckMe, ShownList, Stranger } from './keep';

/**
 * There is no DOM here to render into, and no second window either. `useState`
 * and `useSyncExternalStore` are stood in for with a value a test sets first,
 * since they would otherwise read the real `keep`; `useEffect` is dropped,
 * since the redirect it drives is `afterSignedOut`'s own test, not this one.
 * `useState` is asked for `me` and for `lists`, told apart by the shape of
 * what each starts from.
 */
let controlled: { me: PeckMe; marker: Marker; stranger?: Stranger | null; lists?: ShownList[] } = { me: { kind: 'loading' }, marker: 'none' };

vi.mock('react', async () => {
  const actual = await vi.importActual<typeof import('react')>('react');
  return {
    ...actual,
    useState: (initial: unknown) => {
      const value = typeof initial === 'function' ? (initial as () => unknown)() : initial;
      return Array.isArray(value) ? [controlled.lists ?? [], vi.fn()] : [controlled.me, vi.fn()];
    },
    useEffect: () => {},
    useSyncExternalStore: () => controlled.marker,
  };
});

// The strip is its own test, and would read these stand-ins as its own state.
vi.mock('./components/StatusStrip', () => ({ StatusStrip: () => 'the status strip' }));
vi.mock('./components/StrangerBlock', () => ({ StrangerBlock: () => 'the stranger block' }));
vi.mock('./lib/useStranger', () => ({ useStranger: () => controlled.stranger ?? null }));

// The avatar's button is its own test too, for the same reason.
vi.mock('./components/AvatarButton', () => ({ AvatarButton: ({ name }: { name: string }) => `the avatar of ${name}` }));

// The list screen is HA-3022's own, read here only as "App drew it, or didn't".
vi.mock('./components/ListScreen', () => ({ ListScreen: ({ listKey }: { listKey: string }) => `the list screen for ${listKey}` }));

// The todo page is HA-3028's own, read the same way; this hook has no `useState`/`useSyncExternalStore` stand-in
// above, so it is mocked whole, computing the real route fresh from `location` each time it is asked.
vi.mock('./components/TodoPage', () => ({ TodoPage: ({ list, todoRef }: { list: string; todoRef: string }) => `the todo page for ${list}/${todoRef}` }));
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

  it('links to every kept list instead of saying nothing is here', () => {
    const lists = [{ key: 'FERN', full: { name: 'Chores' } }] as unknown as ShownList[];
    controlled = { me: { kind: 'named', name: 'Mary' }, marker: 'none', lists };

    const html = markup();

    expect(html).toContain('<a href="/peck/lists/FERN">Chores</a>');
    expect(html).not.toContain('Nothing is here yet.');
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
