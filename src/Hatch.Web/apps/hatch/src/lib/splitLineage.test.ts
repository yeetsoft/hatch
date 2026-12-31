import { describe, expect, it } from 'vitest';
import { splitLines } from './splitLineage';

describe('splitLines', () => {
  it('says where the rest waits for the half that stayed, with the day', () => {
    expect(splitLines([{ kind: 'to', at: '2026-12-30T09:15:00Z', otherKey: 'AER-40' }])).toEqual([
      { text: 'Split on 30 December. The rest waits in AER-40.', before: 'Split on 30 December. The rest waits in ', key: 'AER-40', after: '.' },
    ]);
  });

  it('says what the rest was split from', () => {
    expect(splitLines([{ kind: 'from', at: '2026-12-30T09:15:00Z', otherKey: 'AER-12' }])).toEqual([
      { text: 'Split from AER-12.', before: 'Split from ', key: 'AER-12', after: '.' },
    ]);
  });

  it('gives each split its own line, in the order sent', () => {
    const lines = splitLines([
      { kind: 'to', at: '2026-12-02T00:00:00Z', otherKey: 'AER-40' },
      { kind: 'to', at: '2026-12-30T00:00:00Z', otherKey: 'AER-41' },
    ]);

    expect(lines.map((l) => l.text)).toEqual([
      'Split on 2 December. The rest waits in AER-40.',
      'Split on 30 December. The rest waits in AER-41.',
    ]);
  });

  it('names no key for a half the reader may not see, and gives no link', () => {
    const lines = splitLines([
      { kind: 'to', at: '2026-12-30T00:00:00Z', otherKey: null },
      { kind: 'from', at: '2026-12-30T00:00:00Z', otherKey: null },
    ]);

    expect(lines.map((l) => l.text)).toEqual([
      'Split on 30 December. The rest waits in a ticket you cannot see.',
      'Split from a ticket you cannot see.',
    ]);
    expect(lines.every((l) => l.key === null)).toBe(true);
  });

  it('is empty for a ticket that was never split', () => {
    expect(splitLines([])).toEqual([]);
    expect(splitLines(undefined)).toEqual([]);
  });
});
