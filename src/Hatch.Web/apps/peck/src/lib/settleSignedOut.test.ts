import { describe, expect, it, vi } from 'vitest';
import type { Marker, PeckMe } from '../keep';
import { settleSignedOut, type SettleSignedOut } from './settleSignedOut';

function fakes(marker: Marker, answer: PeckMe, settle: () => void = () => {}) {
  const d = {
    marker,
    settleOwed: vi.fn(async () => settle()),
    readMe: vi.fn(async () => answer),
    clearMarker: vi.fn(),
    reload: vi.fn(),
    goToSignIn: vi.fn(),
    live: () => true,
  } satisfies SettleSignedOut;
  return d;
}

describe('settleSignedOut', () => {
  it('does not ask who is signed in, or clear the marker, while Hatch is still owed the call', async () => {
    const d = fakes('owed', { kind: 'named', name: 'Mary' });

    await settleSignedOut(d);

    expect(d.settleOwed).toHaveBeenCalledTimes(1);
    expect(d.readMe).not.toHaveBeenCalled();
    expect(d.clearMarker).not.toHaveBeenCalled();
    expect(d.reload).not.toHaveBeenCalled();
  });

  it('leaves the asking to the next run even where the call lands', async () => {
    let marker: Marker = 'owed';
    const d = fakes('owed', { kind: 'named', name: 'Mary' }, () => (marker = 'done'));

    await settleSignedOut(d);

    expect(marker).toBe('done');
    expect(d.readMe).not.toHaveBeenCalled();
    expect(d.clearMarker).not.toHaveBeenCalled();
  });

  it('clears the marker and reloads once a done marker meets somebody signed in again', async () => {
    const d = fakes('done', { kind: 'named', name: 'Mary' });

    await settleSignedOut(d);

    expect(d.settleOwed).not.toHaveBeenCalled();
    expect(d.clearMarker).toHaveBeenCalledTimes(1);
    expect(d.reload).toHaveBeenCalledTimes(1);
  });

  it('goes to sign in where a done marker meets nobody', async () => {
    const d = fakes('done', { kind: 'signed-out' });

    await settleSignedOut(d);

    expect(d.goToSignIn).toHaveBeenCalledTimes(1);
    expect(d.clearMarker).not.toHaveBeenCalled();
  });

  it('drops an answer that arrives after the caller moved on', async () => {
    const d = { ...fakes('done', { kind: 'named', name: 'Mary' }), live: () => false };

    await settleSignedOut(d);

    expect(d.clearMarker).not.toHaveBeenCalled();
    expect(d.reload).not.toHaveBeenCalled();
  });

  it('does nothing without a marker', async () => {
    const d = fakes('none', { kind: 'named', name: 'Mary' });

    await settleSignedOut(d);

    expect(d.settleOwed).not.toHaveBeenCalled();
    expect(d.readMe).not.toHaveBeenCalled();
  });
});
