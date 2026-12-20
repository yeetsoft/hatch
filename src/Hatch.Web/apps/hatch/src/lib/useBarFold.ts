import { createContext, useContext } from 'react';

/**
 * What the bar has folded into the gear, and the open state of the two things
 * the gear's rows open.
 *
 * `Modal` is not portalled and the gear's panel is hidden while it is shut, so
 * the usage dialog and the attention panel cannot live inside the gear. They
 * stay in the bar, always mounted, and the rows in the gear set the state here.
 * The fold flags come from the two width hooks today; the fold story (HA-3729)
 * swaps their source for a measured one without touching a reader.
 *
 * The context and its hook in a file of their own, for the reason
 * lib/useAttentionContext.ts gives. The provider is components/BarFoldProvider.tsx.
 */
export interface BarFoldValue {
  /** The battery is not in the bar: its row is the gear's first. */
  batteryFolded: boolean;
  /** The attention control is not in the bar: its row is in the gear. */
  robotFolded: boolean;
  usageOpen: boolean;
  setUsageOpen: (open: boolean) => void;
  attentionOpen: boolean;
  setAttentionOpen: (open: boolean) => void;
}

export const BarFoldContext = createContext<BarFoldValue | null>(null);

/** Thrown outside the provider, as `useAttentionContext()` is. */
export function useBarFold(): BarFoldValue {
  const held = useContext(BarFoldContext);
  if (!held) throw new Error('useBarFold outside BarFoldProvider');
  return held;
}
