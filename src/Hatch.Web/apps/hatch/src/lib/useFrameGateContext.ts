import { createContext, useContext, useEffect } from "react";

/** How long the frame's own reads wait for the page to say it has drawn.
 *
 *  Long enough for the board's read in a quiet moment (0.7 to 1.0 s to first
 *  byte), short enough that a person waited on still sees the badge almost at
 *  once. A page that never says it has drawn gets exactly this. */
export const FRAME_CEILING_MS = 3000;

export interface FrameGateValue {
  /** True once the page has drawn from its first read, or the ceiling has passed. */
  open: boolean;
  /** Says the page has drawn. Opens the gate; never closes it. */
  markDrawn: () => void;
}

/**
 * Whether the frame's background reads - the attention bar, the battery, the
 * unseen-replies count - may start yet.
 *
 * Open without a provider, so a surface drawn alone (a unit test, a print
 * view) is never held. The provider is components/FrameGateProvider.tsx, in a
 * file of its own for lib/useAttentionContext.ts's reason: a module exporting
 * both a component and a hook cannot be hot-reloaded.
 */
export const FrameGateContext = createContext<FrameGateValue>({
  open: true,
  markDrawn: () => {},
});

/** Whether the frame's own reads may start. */
export function useFrameOpen(): boolean {
  return useContext(FrameGateContext).open;
}

/** A page calls this with whether it has drawn from its own first read. The
    gate opens the first time it is true, and stays open for the app's life. */
export function useFrameDrawn(drawn: boolean): void {
  const { markDrawn } = useContext(FrameGateContext);
  useEffect(() => {
    if (drawn) markDrawn();
  }, [drawn, markDrawn]);
}

/** Calls `open` once, after the ceiling. Returns what cancels it. */
export function openAfterCeiling(open: () => void): () => void {
  const timer = setTimeout(open, FRAME_CEILING_MS);
  return () => clearTimeout(timer);
}
