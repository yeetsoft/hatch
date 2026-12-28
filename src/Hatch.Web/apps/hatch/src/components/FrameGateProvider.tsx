import { useCallback, useEffect, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { FrameGateContext, openAfterCeiling } from "../lib/useFrameGateContext";

/**
 * Holds the frame's background reads back until the page has drawn.
 *
 * Sits above the providers that poll (App.tsx). It opens once, on whichever
 * comes first: a page saying it has drawn (`useFrameDrawn`) or the ceiling
 * running out. It never closes again, so moving between pages does not stop
 * and restart a poll.
 */
export function FrameGateProvider({ children }: { children: ReactNode }) {
  const [open, setOpen] = useState(false);
  const markDrawn = useCallback(() => setOpen(true), []);

  useEffect(() => openAfterCeiling(markDrawn), [markDrawn]);

  const value = useMemo(() => ({ open, markDrawn }), [open, markDrawn]);
  return (
    <FrameGateContext.Provider value={value}>
      {children}
    </FrameGateContext.Provider>
  );
}
