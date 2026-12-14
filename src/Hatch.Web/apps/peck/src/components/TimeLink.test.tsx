import { renderToStaticMarkup } from 'react-dom/server';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { findAll } from './testHelpers';

const go = vi.fn();
vi.mock('../lib/useRoute', () => ({ go: (path: string) => go(path) }));

const { TimeLink } = await import('./TimeLink');

beforeEach(() => go.mockReset());

describe('<TimeLink>', () => {
  it('is a link to the Time page, drawn like Report by default', () => {
    expect(renderToStaticMarkup(<TimeLink />)).toBe('<a class="peck-list-report" href="/peck/time">Time</a>');
  });

  it('takes the class it is given', () => {
    expect(renderToStaticMarkup(<TimeLink className="peck-button" />)).toBe('<a class="peck-button" href="/peck/time">Time</a>');
  });

  it('opens the page in place on a plain click, and leaves a modified one to the browser', () => {
    const link = findAll(TimeLink({}), 'a')[0];
    const plain = vi.fn();
    const meta = vi.fn();

    link.props.onClick({ button: 0, preventDefault: plain });
    link.props.onClick({ button: 0, metaKey: true, preventDefault: meta });
    link.props.onClick({ button: 1, preventDefault: meta });

    expect(plain).toHaveBeenCalled();
    expect(go).toHaveBeenCalledExactlyOnceWith('/peck/time');
    expect(meta).not.toHaveBeenCalled();
  });
});
