import { describe, expect, it, vi } from 'vitest';
import { onceEach } from './onceEach';

describe('a run made once for each object', () => {
  it('runs once for the same object, while it is under way and after it has ended', async () => {
    const run = vi.fn().mockResolvedValue(undefined);
    const once = onceEach<{ key: string }>(run);
    const item = { key: 'PECK-1' };

    await Promise.all([once(item), once(item)]);
    await once(item);

    expect(run).toHaveBeenCalledTimes(1);
  });

  it('holds every call until that one run ends', async () => {
    let end = () => {};
    const once = onceEach<object>(() => new Promise<void>((resolve) => (end = resolve)));
    const item = {};
    const ended: string[] = [];

    const first = once(item).then(() => ended.push('first'));
    const second = once(item).then(() => ended.push('second'));
    await Promise.resolve();
    expect(ended).toEqual([]);

    end();
    await Promise.all([first, second]);
    expect(ended).toEqual(['first', 'second']);
  });

  it('runs each of two objects, though they read alike', async () => {
    const run = vi.fn().mockResolvedValue(undefined);
    const once = onceEach<{ key: string }>(run);
    const one = { key: 'PECK-1' };
    const other = { key: 'PECK-1' };

    await once(one);
    await once(other);

    expect(run.mock.calls).toEqual([[one], [other]]);
  });
});
