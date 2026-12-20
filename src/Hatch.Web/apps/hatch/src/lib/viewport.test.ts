import { describe, expect, it } from 'vitest';
import {
  BATTERY_FOLD_QUERY,
  isStandalone,
  matchesCoarse,
  matchesPhone,
  matchesStandalone,
  matchesWidePanel,
  MENU_FOLD_QUERY,
  PANEL_QUERY,
  PHONE_QUERY,
  ROBOT_FOLD_QUERY,
  SMALL_BAR_QUERY,
} from './viewport';

describe('PHONE_QUERY', () => {
  it('is the one breakpoint, written the same way everywhere it appears', () => {
    expect(PHONE_QUERY).toBe('(max-width: 40rem)');
  });
});

describe('the bar\'s fold lines', () => {
  it('folds the menus up to 75rem and draws the small forms up to 62.5rem', () => {
    expect(MENU_FOLD_QUERY).toBe('(max-width: 75rem)');
    expect(SMALL_BAR_QUERY).toBe('(max-width: 62.5rem)');
  });
});

describe('the battery and robot fold lines', () => {
  it('are in rem, the robot line narrower than the battery line', () => {
    expect(BATTERY_FOLD_QUERY).toBe('(max-width: 22.5625rem)');
    expect(ROBOT_FOLD_QUERY).toBe('(max-width: 19.5625rem)');
  });
});

describe('matchesPhone', () => {
  /* This workspace's tests run in plain Node (no jsdom) - window itself is
     absent, not just matchMedia. usePhone() needs a DOM to exercise beyond
     this, so it's the browser pass's, not a unit test's. */
  it('answers false where window is absent', () => {
    expect(matchesPhone()).toBe(false);
  });
});

describe('PANEL_QUERY', () => {
  it('is the one breakpoint, written the same way everywhere it appears', () => {
    expect(PANEL_QUERY).toBe('(min-width: 66.25rem)');
  });
});

describe('matchesWidePanel', () => {
  /* Same reasoning as matchesPhone's own test: window itself is absent in
     this workspace's tests, so the guard chain has to short-circuit first. */
  it('answers false where window is absent', () => {
    expect(matchesWidePanel()).toBe(false);
  });
});

describe('matchesCoarse', () => {
  /* Same reasoning as matchesPhone's own test: window itself is absent in
     this workspace's tests, so the guard chain has to short-circuit first. */
  it('answers false where window is absent', () => {
    expect(matchesCoarse()).toBe(false);
  });
});

describe('isStandalone', () => {
  it('is true when both signals say so', () => {
    expect(isStandalone(true, true)).toBe(true);
  });

  it('is false when neither signal says so', () => {
    expect(isStandalone(false, false)).toBe(false);
  });

  it('is true from the display-mode match alone', () => {
    expect(isStandalone(true, false)).toBe(true);
  });

  it('is true from the iOS flag alone', () => {
    expect(isStandalone(false, true)).toBe(true);
  });
});

describe('matchesStandalone', () => {
  /* Same reasoning as matchesPhone's own test: window itself is absent in
     this workspace's tests, so the guard chain has to short-circuit before
     ever reaching window.navigator. */
  it('answers false where window is absent', () => {
    expect(matchesStandalone()).toBe(false);
  });
});
