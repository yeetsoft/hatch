import { renderToStaticMarkup } from 'react-dom/server';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { staiffCoversWholeBoardWords, weeksHeadingWords } from '../lib/staiff';
import { StaiffPage } from './StaiffPage';

/* No DOM and no effects: react-dom/server draws the page before any read
   answers, as GooseAction.test.tsx draws its rows. What it pins is the title
   and the one line a narrowed caller is given. */

const calls = vi.hoisted(() => ({ list: [] as string[] }));
let mode: 'all' | 'some' = 'all';

vi.mock('../lib/useMe', () => ({
  useMe: () => ({ me: { kind: 'person', name: 'a', role: 'admin', scope: { mode, projectIds: [] } }, isAdmin: true }),
}));
vi.mock('../api/client', () => {
  const track = (name: string) => () => {
    calls.list.push(name);
    return Promise.resolve(null);
  };
  return {
    getStaiff: track('part'),
    getStaiffPasses: track('passes'),
    getStaiffLooks: track('looks'),
    getStaiffThreads: track('threads'),
    getWaitingForMe: track('waiting'),
    getWaiting: track('waiting-all'),
    getWaitWeeks: track('weeks'),
    getStaiffActions: track('actions'),
    getStaiffProposals: track('proposals'),
  };
});

const html = (): string =>
  renderToStaticMarkup(
    <MemoryRouter>
      <StaiffPage />
    </MemoryRouter>,
  );

beforeEach(() => {
  calls.list = [];
});

describe('StaiffPage', () => {
  it('is titled Chief of Staiff, and says nothing about scope to a caller who reaches the whole board', () => {
    mode = 'all';
    const out = html();
    expect(out).toContain('Chief of Staiff');
    expect(out).not.toContain(staiffCoversWholeBoardWords());
    expect(out).toContain(weeksHeadingWords());
  });

  it('gives a narrowed caller the one line and no call', () => {
    mode = 'some';
    const out = html();
    expect(out).toContain(staiffCoversWholeBoardWords());
    expect(out).not.toContain(weeksHeadingWords());
    expect(calls.list).toEqual([]);
  });
});
