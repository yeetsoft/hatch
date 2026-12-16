/* Which of the New issue dialogs are open, and whether another would fit, with no React and no DOM in
   it so a node test can drive it with plain numbers.

   There is a pool of dialogs that stay mounted, each under its slot's number, so one that is closed keeps
   what was typed in it. What is open is the slots' numbers in the order they were opened, which is the
   order they are drawn in, left to right. */

/** The most dialogs open at once, and the size of the pool. */
export const MAX_DIALOGS = 3;

/** The least width a dialog is given, in rem: Modal.css's `min-width: min(24rem, 100%)`. */
export const LEAST_DIALOG_REM = 24;

/** The gap between dialogs, and the overlay's padding either side, in px: `--sp-4` for both, as
    Modal.css has them. */
const GAP_PX = 16;
const PAD_PX = 16;

/** The slot a first dialog opens in: the lowest, always, so the draft left in it is the one that comes back. */
export function openFirst(open: number[]): number[] {
  return open.length > 0 ? open : [0];
}

/** The slot another dialog opens in - the lowest that is closed - or `null` when all are open. */
export function nextClosed(open: number[], size: number = MAX_DIALOGS): number | null {
  for (let slot = 0; slot < size; slot++) if (!open.includes(slot)) return slot;
  return null;
}

/** The open slots with another opened after the last, or as they were when none is closed. */
export function openAnother(open: number[], size: number = MAX_DIALOGS): number[] {
  const slot = nextClosed(open, size);
  return slot === null ? open : [...open, slot];
}

/** The open slots without `slot`, the rest keeping their order. */
export function closeSlot(open: number[], slot: number): number[] {
  return open.includes(slot) ? open.filter((s) => s !== slot) : open;
}

/** Every slot, the open ones first in the order they were opened and then the closed ones. A slot is
    drawn from this list under its own key, so one that closes or opens is moved, not remounted. */
export function slotOrder(open: number[], size: number = MAX_DIALOGS): number[] {
  const closed = Array.from({ length: size }, (_, slot) => slot).filter((slot) => !open.includes(slot));
  return [...open, ...closed];
}

/**
 * Whether the button for another dialog is drawn: one is open, fewer than three are, and one more would
 * still get its least width on this screen. `remPx` is the root font size, since the least width is in rem.
 * A phone never has room for two, so it is never drawn there.
 */
export function canAddDialog(open: number, innerWidth: number, remPx: number): boolean {
  if (open < 1 || open >= MAX_DIALOGS) return false;
  const next = open + 1;
  return next * LEAST_DIALOG_REM * remPx + (next - 1) * GAP_PX + 2 * PAD_PX <= innerWidth;
}
