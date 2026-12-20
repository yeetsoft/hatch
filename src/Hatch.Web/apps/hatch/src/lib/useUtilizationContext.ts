import { createContext, useContext } from 'react';
import type { Utilization } from '../types';

/**
 * What `useUtilization()` answers, and the clock the battery's phrases read,
 * shared by the battery in the bar and its row in the gear. A second call to
 * the hook would be a second poll that could land a beat apart from the first.
 * The provider is components/UtilizationProvider.tsx.
 */
export interface UtilizationContextValue {
  reading: Utilization | null;
  refresh: () => Promise<void>;
  now: Date;
}

export const UtilizationContext = createContext<UtilizationContextValue | null>(null);

/** Thrown outside the provider, as `useAttentionContext()` is. */
export function useUtilizationContext(): UtilizationContextValue {
  const held = useContext(UtilizationContext);
  if (!held) throw new Error('useUtilizationContext outside UtilizationProvider');
  return held;
}
