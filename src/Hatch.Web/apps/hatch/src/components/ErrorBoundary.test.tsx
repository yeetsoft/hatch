import { describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { ErrorBoundary } from './ErrorBoundary';

vi.mock('../lib/clientLogger', () => ({ clientLogger: { error: vi.fn() } }));

/* There is no DOM here, and a server render does not catch a throw, so the
   boundary is driven as the object it is: handed a caught error, then asked
   what it draws and whether a new key clears it. The browser case in
   BoardLoadsItsOwnCodeTests holds the real thing. */
function caught(props: ConstructorParameters<typeof ErrorBoundary>[0]) {
  const boundary = new ErrorBoundary(props);
  boundary.state = ErrorBoundary.getDerivedStateFromError(new Error('chunk gone'));
  const setState = vi.fn();
  boundary.setState = setState;
  return { boundary, setState };
}

describe('ErrorBoundary', () => {
  it('draws its fallback, not the error, when it has one', () => {
    const { boundary } = caught({ children: null, fallback: <p>no page here</p> });
    expect(renderToStaticMarkup(<>{boundary.render()}</>)).toBe('<p>no page here</p>');
  });

  it('says what crashed when it has no fallback', () => {
    const { boundary } = caught({ children: null });
    const html = renderToStaticMarkup(<>{boundary.render()}</>);
    expect(html).toContain('Hatch crashed');
    expect(html).toContain('chunk gone');
  });

  it('clears the error when the reset key changes, and only then', () => {
    const { boundary, setState } = caught({ children: null, resetKey: '/b' });
    boundary.componentDidUpdate({ children: null, resetKey: '/b' });
    expect(setState).not.toHaveBeenCalled();
    boundary.componentDidUpdate({ children: null, resetKey: '/a' });
    expect(setState).toHaveBeenCalledWith({ error: null });
  });

  it('draws its children when nothing was caught', () => {
    const boundary = new ErrorBoundary({ children: <p>the page</p>, fallback: <p>no page here</p> });
    expect(renderToStaticMarkup(<>{boundary.render()}</>)).toBe('<p>the page</p>');
  });
});
