import { afterEach, describe, expect, it } from 'vitest';
import { holdBusy, isBusy } from './busy';
import { mayTakeOver, type Moment } from './quiet';

describe('the quiet rule', () => {
  it.each<[Moment, boolean, boolean]>([
    ['open', false, true],
    ['open', true, true],
    ['hidden', false, true],
    ['hidden', true, false],
    ['visible', false, false],
    ['visible', true, false],
  ])('at %s with busy %s says %s', (moment, busy, expected) => {
    expect(mayTakeOver({ moment, busy })).toBe(expected);
  });
});

describe('the quiet rule over what is busy', () => {
  const releases: (() => void)[] = [];
  afterEach(() => releases.splice(0).forEach((release) => release()));

  const hiddenNow = () => mayTakeOver({ moment: 'hidden', busy: isBusy() });

  it('lets go at the background when nothing is held', () => {
    expect(hiddenNow()).toBe(true);
  });

  it.each(['draft', 'sheet', 'send', 'meeting', 'focus'])('is held in the background by %s, and let go by its release', (reason) => {
    const release = holdBusy(reason);
    releases.push(release);

    expect(hiddenNow()).toBe(false);

    release();

    expect(hiddenNow()).toBe(true);
  });

  it('is held until every reason is released', () => {
    const draft = holdBusy('draft');
    const sheet = holdBusy('sheet');
    releases.push(draft, sheet);

    draft();
    expect(hiddenNow()).toBe(false);

    sheet();
    expect(hiddenNow()).toBe(true);
  });

  it('is not held at open by anything', () => {
    releases.push(holdBusy('draft'));

    expect(mayTakeOver({ moment: 'open', busy: isBusy() })).toBe(true);
  });
});
