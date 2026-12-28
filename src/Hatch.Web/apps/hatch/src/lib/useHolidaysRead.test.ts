import { beforeEach, describe, expect, it, vi } from 'vitest';

const getHolidays = vi.fn();
const keepHolidays = vi.fn();
vi.mock('../api/client', () => ({ getHolidays: () => getHolidays() }));
vi.mock('@hatch/ui/holiday', () => ({ keepHolidays: (answer: unknown) => keepHolidays(answer) }));

import { readHolidays } from './useHolidaysRead';

/* No DOM test environment exists, so no effect runs here: the hook only calls readHolidays once, and the
   read is the function tested directly. */
describe('readHolidays', () => {
  beforeEach(() => {
    getHolidays.mockReset();
    keepHolidays.mockReset();
  });

  it('keeps the answer the installation gave', async () => {
    const answer = { enabled: true, choices: { halloween: false } };
    getHolidays.mockResolvedValueOnce(answer);
    await readHolidays();
    expect(keepHolidays).toHaveBeenCalledExactlyOnceWith(answer);
  });

  it('keeps nothing and throws nothing when the read fails', async () => {
    getHolidays.mockRejectedValueOnce(new Error('503'));
    await expect(readHolidays()).resolves.toBeUndefined();
    expect(keepHolidays).not.toHaveBeenCalled();
  });
});
