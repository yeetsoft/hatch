import { describe, expect, it, vi } from 'vitest';
import { originChain } from './contribution';
import { MAX_ANCESTORS, climbParents } from './useOriginAncestors';
import type { IssueCard } from '../types';

const card = (key: string, parentKey: string | null, over: Partial<IssueCard> = {}): IssueCard =>
  ({ key, parentKey, ...over }) as IssueCard;

/** A read that answers from `known`, one request's keys at a time. */
const reading = (known: IssueCard[]) =>
  vi.fn(async (keys: string[]) => known.filter((c) => keys.includes(c.key)));

describe('climbParents', () => {
  it('climbs a card at a time to the top, nearest first', async () => {
    const read = reading([card('AA-3', 'AA-2'), card('AA-2', 'AA-1'), card('AA-1', null)]);

    expect((await climbParents('AA-3', read)).map((c) => c.key)).toEqual(['AA-3', 'AA-2', 'AA-1']);
    expect(read.mock.calls.map(([keys]) => keys)).toEqual([['AA-3'], ['AA-2'], ['AA-1']]);
  });

  it('asks nothing of an issue with no parent', async () => {
    const read = reading([]);

    expect(await climbParents(null, read)).toEqual([]);
    expect(read).not.toHaveBeenCalled();
  });

  it('stops at a card the server leaves out', async () => {
    const read = reading([card('AA-3', 'AA-2')]);

    expect((await climbParents('AA-3', read)).map((c) => c.key)).toEqual(['AA-3']);
  });

  it('stops at a loop rather than spin', async () => {
    const read = reading([card('AA-2', 'AA-1'), card('AA-1', 'AA-2')]);

    expect((await climbParents('AA-2', read)).map((c) => c.key)).toEqual(['AA-2', 'AA-1']);
  });

  it('stops at the cap', async () => {
    const chain = Array.from({ length: MAX_ANCESTORS + 10 }, (_, i) => card(`AA-${i + 1}`, `AA-${i + 2}`));

    expect(await climbParents('AA-1', reading(chain))).toHaveLength(MAX_ANCESTORS);
  });

  it('feeds originChain what the board once did', async () => {
    const contribution = { originInstance: 'x' } as unknown as IssueCard['contribution'];
    const read = reading([card('AA-3', 'AA-2'), card('AA-2', 'AA-1', { contribution }), card('AA-1', null)]);

    const above = await climbParents('AA-3', read);

    expect(originChain('AA-3', above).map((c) => c.key)).toEqual(['AA-2']);
  });
});
