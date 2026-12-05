import { afterEach, describe, expect, it } from 'vitest';
import { busyReasons, holdBusy, isBusy } from './busy';

const releases: (() => void)[] = [];
const hold = (reason: string) => {
  const release = holdBusy(reason);
  releases.push(release);
  return release;
};

afterEach(() => {
  releases.splice(0).forEach((release) => release());
  expect(isBusy()).toBe(false);
});

describe('being busy', () => {
  it('is not, with nothing held', () => {
    expect(isBusy()).toBe(false);
    expect(busyReasons()).toEqual([]);
  });

  it.each(['draft', 'sheet', 'send', 'meeting', 'focus'])('is held for %s and let go on release', (reason) => {
    const release = hold(reason);

    expect(isBusy()).toBe(true);
    expect(busyReasons()).toEqual([reason]);

    release();

    expect(isBusy()).toBe(false);
    expect(busyReasons()).toEqual([]);
  });

  it('lets go once when a release is called twice', () => {
    const first = hold('sheet');
    hold('sheet');

    first();
    first();

    expect(busyReasons()).toEqual(['sheet']);
  });

  it('needs a release for each hold, even of the same reason', () => {
    const first = hold('draft');
    const second = hold('draft');

    first();
    expect(isBusy()).toBe(true);

    second();
    expect(isBusy()).toBe(false);
  });

  it('stays while any one reason is held', () => {
    const draft = hold('draft');
    const sheet = hold('sheet');

    draft();
    expect(busyReasons()).toEqual(['sheet']);

    sheet();
    expect(isBusy()).toBe(false);
  });
});
