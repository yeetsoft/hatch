import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { NeedsBoard } from './NeedsBoard';
import type { Board } from '../types';

/* No DOM runner: rendered from props alone, the way IssuePage.comments.test.tsx is. */
vi.mock('@hatch/ui', async (orig) => ({ ...(await orig<typeof import('@hatch/ui')>()), useTheme: () => ({ resolved: 'light', palette: null }) }));
afterEach(() => vi.unstubAllGlobals());

const board = { statuses: [], issues: [] } as unknown as Board;

const draw = (props: Partial<Parameters<typeof NeedsBoard>[0]>) =>
  renderToStaticMarkup(
    <NeedsBoard board={null} error={null} id="origin" title="Origin" {...props}>
      {(loaded) => <p>drawn from {loaded.issues.length} cards</p>}
    </NeedsBoard>,
  );

describe('NeedsBoard', () => {
  it('draws the section once the board is here', () => {
    expect(draw({ board })).toContain('drawn from 0 cards');
  });

  it('keeps the heading and says the board is loading until then', () => {
    const html = draw({});
    expect(html).toContain('Origin');
    expect(html).toContain('Loading the board…');
    expect(html).not.toContain('drawn from');
  });

  it('puts the failure in the section, under its own heading', () => {
    const html = draw({ error: 'The server said no.' });
    expect(html).toContain('Origin');
    expect(html).toContain('Could not read the board: The server said no.');
  });

  it('draws nothing while loading where it is quiet, but still says a failure', () => {
    expect(draw({ quiet: true })).toBe('');
    expect(draw({ quiet: true, error: 'It failed.' })).toContain('It failed.');
  });

  it('draws nothing at all where the section would not draw', () => {
    expect(draw({ when: false })).toBe('');
    expect(draw({ when: false, board })).toBe('');
    expect(draw({ when: false, error: 'It failed.' })).toBe('');
  });
});
