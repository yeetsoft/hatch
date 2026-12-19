import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';

const getUnseenCount = vi.fn();
vi.mock('../api/client', () => ({ getUnseenCount: () => getUnseenCount() }));

import { UnseenRepliesProvider, useUnseenReplies } from './useUnseenReplies';

function Probe() {
  return <>{useUnseenReplies()}</>;
}

/* No DOM test environment exists, so renderToStaticMarkup runs no effects. What it does hold is what is drawn
   before any read has answered. */
describe('useUnseenReplies', () => {
  it('answers 0 with no provider, so no mark is drawn', () => {
    expect(renderToStaticMarkup(<Probe />)).toBe('0');
  });

  it('answers 0 until a read has answered', () => {
    const html = renderToStaticMarkup(
      <MemoryRouter>
        <UnseenRepliesProvider>
          <Probe />
        </UnseenRepliesProvider>
      </MemoryRouter>,
    );
    expect(html).toBe('0');
    expect(getUnseenCount).not.toHaveBeenCalled();
  });
});
