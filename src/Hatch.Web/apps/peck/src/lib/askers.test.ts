import { describe, expect, it } from 'vitest';
import { askersOf } from './askers';

const asked = (name: string | null, createdAt: string) => ({ askedBy: name === null ? null : { name, personId: null }, createdAt });

describe('askersOf', () => {
  it('puts the name that asked most recently first', () => {
    const names = askersOf({
      askedByNames: ['Ana', 'Ben', 'Cy'],
      open: [asked('Ana', '2026-12-01T09:00:00Z'), asked('Cy', '2026-12-04T09:00:00Z')],
      closed: [asked('Ben', '2026-12-03T09:00:00Z')],
    });

    expect(names).toEqual(['Cy', 'Ben', 'Ana']);
  });

  it('counts a name by its newest todo, whichever side of the list it is on', () => {
    const names = askersOf({
      askedByNames: ['Ana', 'Ben'],
      open: [asked('Ana', '2026-12-01T09:00:00Z'), asked('Ben', '2026-12-02T09:00:00Z')],
      closed: [asked('Ana', '2026-12-05T09:00:00Z')],
    });

    expect(names).toEqual(['Ana', 'Ben']);
  });

  it('follows with the names no todo in the copy carries, alphabetical', () => {
    const names = askersOf({
      askedByNames: ['Zed', 'Ana', 'Ben'],
      open: [asked('Ben', '2026-12-02T09:00:00Z'), asked(null, '2026-12-05T09:00:00Z')],
      closed: [],
    });

    expect(names).toEqual(['Ben', 'Ana', 'Zed']);
  });

  it('includes a name typed here and not yet in what Hatch sent', () => {
    expect(askersOf({ askedByNames: ['Ana'], open: [asked('New', '2026-12-06T09:00:00Z')], closed: [] })).toEqual(['New', 'Ana']);
  });

  it('is empty for a list that has heard from nobody', () => {
    expect(askersOf({ askedByNames: [], open: [asked(null, '2026-12-01T09:00:00Z')], closed: [] })).toEqual([]);
  });
});
