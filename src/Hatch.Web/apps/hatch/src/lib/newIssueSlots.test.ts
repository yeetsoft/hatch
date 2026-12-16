import { describe, expect, it } from 'vitest';
import { LEAST_DIALOG_REM, MAX_DIALOGS, canAddDialog, closeSlot, nextClosed, openAnother, openFirst, slotOrder } from './newIssueSlots';

describe('which dialogs are open', () => {
  it('opens slot 0 when none is open, and leaves what is open as it is', () => {
    expect(openFirst([])).toEqual([0]);
    expect(openFirst([1])).toEqual([1]);
  });

  it('opens the lowest closed slot after the last, up to three', () => {
    expect(openAnother([0])).toEqual([0, 1]);
    expect(openAnother([0, 1])).toEqual([0, 1, 2]);
    expect(openAnother([0, 1, 2])).toEqual([0, 1, 2]);
  });

  it('reuses a slot that was closed, which still has its draft', () => {
    expect(openAnother([2, 1])).toEqual([2, 1, 0]);
    expect(nextClosed([0, 2])).toBe(1);
    expect(nextClosed([0, 1, 2])).toBeNull();
  });

  it('closes one and keeps the order of the rest', () => {
    expect(closeSlot([0, 1, 2], 1)).toEqual([0, 2]);
    expect(closeSlot([0, 2], 1)).toEqual([0, 2]);
  });

  it('draws the open ones first in the order they opened, then the closed ones', () => {
    expect(slotOrder([])).toEqual([0, 1, 2]);
    expect(slotOrder([2, 0])).toEqual([2, 0, 1]);
  });

  it('never moves an open slot past another when one opens or closes', () => {
    let open = openFirst([]);
    const seen = [slotOrder(open).slice(0, open.length)];
    open = openAnother(open);
    seen.push(slotOrder(open).slice(0, open.length));
    open = openAnother(open);
    open = closeSlot(open, 0);
    seen.push(slotOrder(open).slice(0, open.length));
    open = openAnother(open);
    seen.push(slotOrder(open).slice(0, open.length));
    expect(seen).toEqual([[0], [0, 1], [1, 2], [1, 2, 0]]);
  });
});

describe('canAddDialog', () => {
  const rem = 16;

  it('is drawn on a desk while one more still gets its least width', () => {
    expect(canAddDialog(1, 1920, rem)).toBe(true);
    expect(canAddDialog(2, 1920, rem)).toBe(true);
    expect(canAddDialog(2, 1280, rem)).toBe(true);
  });

  it('is not drawn when one more would be squeezed under 24rem', () => {
    // Three at 24rem, two gaps and the overlay's padding: 1152 + 32 + 32.
    expect(canAddDialog(2, 1215, rem)).toBe(false);
    expect(canAddDialog(2, 1216, rem)).toBe(true);
    expect(canAddDialog(2, 1024, rem)).toBe(false);
    expect(canAddDialog(1, 1024, rem)).toBe(true);
  });

  it('is never drawn with three open, none open, or on a phone', () => {
    expect(canAddDialog(3, 4000, rem)).toBe(false);
    expect(canAddDialog(0, 4000, rem)).toBe(false);
    expect(canAddDialog(1, 390, rem)).toBe(false);
    expect(canAddDialog(1, 640, rem)).toBe(false);
  });

  it('reads the least width in rem, so a larger root font asks for more room', () => {
    expect(canAddDialog(1, 900, 16)).toBe(true);
    expect(canAddDialog(1, 900, 20)).toBe(false);
  });

  it('is the constants it says', () => {
    expect(MAX_DIALOGS).toBe(3);
    expect(LEAST_DIALOG_REM).toBe(24);
  });
});
