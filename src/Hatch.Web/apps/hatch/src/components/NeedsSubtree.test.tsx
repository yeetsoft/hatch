import { afterEach, describe, expect, it, vi } from 'vitest';
import { renderToStaticMarkup } from 'react-dom/server';
import { NeedsSubtree } from './NeedsSubtree';
import type { IssueCard } from '../types';

/* No DOM runner: rendered from props alone, the way IssuePage.comments.test.tsx is. */
vi.mock('@hatch/ui', async (orig) => ({ ...(await orig<typeof import('@hatch/ui')>()), useTheme: () => ({ resolved: 'light', palette: null }) }));
afterEach(() => vi.unstubAllGlobals());

const cards: IssueCard[] = [];

const draw = (props: Partial<Parameters<typeof NeedsSubtree>[0]>) =>
  renderToStaticMarkup(
    <NeedsSubtree cards={null} error={null} id="progress" title="Progress" {...props}>
      {(loaded) => <p>drawn from {loaded.length} cards</p>}
    </NeedsSubtree>,
  );

describe('NeedsSubtree', () => {
  it('draws the section once the cards are here, even with none under the issue', () => {
    expect(draw({ cards })).toContain('drawn from 0 cards');
  });

  it('keeps the heading and says it is loading until then', () => {
    const html = draw({});
    expect(html).toContain('Progress');
    expect(html).toContain('Loading what is under this issue…');
    expect(html).not.toContain('drawn from');
  });

  it('puts the failure in the section, under its own heading', () => {
    const html = draw({ error: 'The server said no.' });
    expect(html).toContain('Progress');
    expect(html).toContain('Could not read what is under this issue: The server said no.');
  });

  it('draws nothing while loading where it is quiet, but still says a failure', () => {
    expect(draw({ quiet: true })).toBe('');
    expect(draw({ quiet: true, error: 'It failed.' })).toContain('It failed.');
  });

  it('draws nothing at all where the section would not draw', () => {
    expect(draw({ when: false })).toBe('');
    expect(draw({ when: false, cards })).toBe('');
    expect(draw({ when: false, error: 'It failed.' })).toBe('');
  });
});
