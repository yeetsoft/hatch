import { useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { BarFoldContext } from '../lib/useBarFold';
import { useBatteryFolded, useRobotFolded } from '../lib/viewport';

/**
 * Holds what the bar has folded away and whether the dialog and the panel the
 * folded controls open are showing. Sits inside <AttentionProvider> and around
 * the shell (App.tsx), so the bar's controls and the gear's rows share it.
 */
export function BarFoldProvider({ children }: { children: ReactNode }) {
  const batteryFolded = useBatteryFolded();
  const robotFolded = useRobotFolded();
  const [usageOpen, setUsageOpen] = useState(false);
  const [attentionOpen, setAttentionOpen] = useState(false);

  const value = useMemo(
    () => ({ batteryFolded, robotFolded, usageOpen, setUsageOpen, attentionOpen, setAttentionOpen }),
    [batteryFolded, robotFolded, usageOpen, attentionOpen],
  );

  return <BarFoldContext.Provider value={value}>{children}</BarFoldContext.Provider>;
}
