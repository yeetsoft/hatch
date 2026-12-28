import { useMemo, useState } from 'react';
import type { ReactNode } from 'react';
import { barShape } from '../lib/barFold';
import { BarFoldContext } from '../lib/useBarFold';

/**
 * Holds how far the bar has folded and whether the dialog and the panel the
 * folded controls open are showing. Sits inside <AttentionProvider> and around
 * the shell (App.tsx), so the bar's controls and the gear's rows share it.
 */
export function BarFoldProvider({ children }: { children: ReactNode }) {
  const [step, setStep] = useState(0);
  const [usageOpen, setUsageOpen] = useState(false);
  const [attentionOpen, setAttentionOpen] = useState(false);

  const value = useMemo(
    () => ({ ...barShape(step), step, setStep, usageOpen, setUsageOpen, attentionOpen, setAttentionOpen }),
    [step, usageOpen, attentionOpen],
  );

  return <BarFoldContext.Provider value={value}>{children}</BarFoldContext.Provider>;
}
