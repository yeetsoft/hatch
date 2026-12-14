import { renderToStaticMarkup } from 'react-dom/server';
import { describe, expect, it, vi } from 'vitest';

const getRunningWorkSession = vi.fn();
vi.mock('../api/client', () => ({
  getRunningWorkSession: () => getRunningWorkSession(),
  getPeck: () => Promise.resolve({ enabled: false }),
}));

import { ClockedInProvider, useClockedIn } from './useClockedIn';
import { PeckProvider } from './usePeck';

function Probe() {
  return <>{String(useClockedIn())}</>;
}

describe('useClockedIn with no provider', () => {
  it('answers null, so no mark is drawn', () => {
    expect(renderToStaticMarkup(<Probe />)).toBe('null');
  });
});

/* No DOM test environment exists, so renderToStaticMarkup runs no effects. What it does hold is that Peck is
   off until its own read answers, and that nothing is read or drawn while it is: the public demo answers Peck
   as off, so it reaches the mark with no call. */
describe('ClockedInProvider while Peck is off', () => {
  it('draws null and makes no call', () => {
    const html = renderToStaticMarkup(
      <PeckProvider>
        <ClockedInProvider>
          <Probe />
        </ClockedInProvider>
      </PeckProvider>,
    );
    expect(html).toBe('null');
    expect(getRunningWorkSession).not.toHaveBeenCalled();
  });
});
