import { describe, expect, it } from 'vitest';
import { afterSignedOut } from './afterSignedOut';

describe('afterSignedOut', () => {
  it('is signed in again once Hatch names somebody', () => {
    expect(afterSignedOut({ kind: 'named', name: 'Mary' })).toBe('signed-in-again');
  });

  it('goes to sign in where Hatch agrees there is no grant', () => {
    expect(afterSignedOut({ kind: 'signed-out' })).toBe('go-to-sign-in');
  });

  it('goes to sign in where Hatch refuses, as it does where it says nobody is there', () => {
    expect(afterSignedOut({ kind: 'refused' })).toBe('go-to-sign-in');
  });

  it('stays on the plain page while loading, or on an error', () => {
    expect(afterSignedOut({ kind: 'loading' })).toBe('stay');
    expect(afterSignedOut({ kind: 'error' })).toBe('stay');
  });
});
