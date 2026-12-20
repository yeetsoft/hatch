import { createContext, useContext } from 'react';
import type { BarShape } from './barFold';

/**
 * What the bar has folded (lib/barFold.ts), and the open state of the two
 * things the gear's rows open.
 *
 * `Modal` is not portalled and the gear's panel is hidden while it is shut, so
 * the usage dialog and the attention panel cannot live inside the gear. They
 * stay in the bar, always mounted, and the rows in the gear set the state here.
 * The step is measured from the bar itself (lib/useBarMeter.ts), and the flags
 * are read from it.
 *
 * The context and its hook in a file of their own, for the reason
 * lib/useAttentionContext.ts gives. The provider is components/BarFoldProvider.tsx.
 */
export interface BarFoldValue extends BarShape {
  /** How far the bar has folded, from 0 to the last step. */
  step: number;
  setStep: (step: number) => void;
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
