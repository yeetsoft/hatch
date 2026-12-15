/* Where a dialog's sheet sits while an on-screen keyboard is up, with no React
   and no DOM in it so a node test can drive it with plain numbers.

   `dvh` does not shrink for a keyboard, and a phone pans the visual viewport to
   keep the focused field in view. The sheet has to follow the visual viewport
   instead, or its top slides off screen with nothing left to scroll it back. */

/** How much shorter the visual viewport must be than the layout viewport before
    it counts as a keyboard. A phone's collapsing toolbar shortens it too, by
    about 50-100px, and that must not move the sheet; a keyboard takes far more. */
export const KEYBOARD_MIN_INSET = 120;

export interface ModalViewportInput {
  /** `window.innerHeight`: the layout viewport. */
  innerHeight: number;
  /** `visualViewport.height`. */
  height: number;
  /** `visualViewport.offsetTop`: how far the visual viewport has panned down. */
  offsetTop: number;
  /** `visualViewport.scale`. Left off, it is 1. */
  scale?: number;
}

export interface ModalViewportBox {
  top: number;
  bottom: number;
  height: number;
}

/** The box, in px, the overlay should fill - or `null` when no keyboard is up
    and the overlay should stay as it is. */
export function modalViewport({ innerHeight, height, offsetTop, scale = 1 }: ModalViewportInput): ModalViewportBox | null {
  // A pinch-zoom shrinks the visual viewport as well, and must not move the sheet.
  if (scale > 1) return null;
  if (innerHeight - height < KEYBOARD_MIN_INSET) return null;
  return { top: offsetTop, bottom: Math.max(0, innerHeight - height - offsetTop), height };
}
