import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';
import type { Marker, PeckMe, Stranger } from './keep';

/**
 * There is no DOM here to render into, and no second window either. `useState`
 * and `useSyncExternalStore` are stood in for with a value a test sets first,
 * since they would otherwise read the real `keep`; `useEffect` is dropped,
 * since the redirect it drives is `afterSignedOut`'s own test, not this one.
 */
let controlled: { me: PeckMe; marker: Marker; stranger?: Stranger | null } = { me: { kind: 'loading' }, marker: 'none' };

vi.mock('react', async () => {
  const actual = await vi.importActual<typeof import('react')>('react');
  return {
    ...actual,
    useState: () => [controlled.me, vi.fn()],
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

vi.stubGlobal('location', { pathname: '/peck/', search: '', replace: vi.fn() });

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
});
