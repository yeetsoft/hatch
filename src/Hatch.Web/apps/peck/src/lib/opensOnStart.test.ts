import { beforeEach, describe, expect, it } from 'vitest';
import { forgetLaunch, opensOnStart, takeOpening } from './opensOnStart';
import type { Standing } from './standing';

const clear: Standing = { kind: 'clear' };
const noSignal: Standing = { kind: 'no-signal', saved: 2 };
const signedOut = (waiting: number): Standing => ({ kind: 'signed-out', waiting });

describe('opensOnStart', () => {
  it('opens when the signed-out state begins, from nothing or from no signal', () => {
    expect(opensOnStart(clear, signedOut(6), false)).toBe(true);
    expect(opensOnStart(noSignal, signedOut(6), false)).toBe(true);
  });

  it('does not open while the state goes on, even as the count moves', () => {
    expect(opensOnStart(signedOut(6), signedOut(7), false)).toBe(false);
  });

  it('does not open for any other state', () => {
    expect(opensOnStart(clear, noSignal, false)).toBe(false);
    expect(opensOnStart(clear, { kind: 'sending', sent: 1, of: 2 }, false)).toBe(false);
    expect(opensOnStart(clear, { kind: 'needs-you', aside: 1, sent: 0, of: 0 }, false)).toBe(false);
  });

  it('does not open a second time in a launch', () => {
    expect(opensOnStart(clear, signedOut(6), true)).toBe(false);
  });
});

describe('takeOpening', () => {
  beforeEach(forgetLaunch);

  it('opens once, when the state begins, and then leaves the sheet to a tap', () => {
    expect(takeOpening(clear, signedOut(6))).toBe(true);
    // The state ends and begins again: it is the same launch.
    expect(takeOpening(signedOut(6), clear)).toBe(false);
    expect(takeOpening(clear, signedOut(6))).toBe(false);
  });

  it('opens again in the next launch', () => {
    expect(takeOpening(clear, signedOut(1))).toBe(true);
    forgetLaunch();
    expect(takeOpening(clear, signedOut(1))).toBe(true);
  });
});
