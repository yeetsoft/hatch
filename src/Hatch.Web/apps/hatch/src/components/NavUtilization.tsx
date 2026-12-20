import { hasBattery } from '../lib/utilization';
import { useBarFold } from '../lib/useBarFold';
import { useUtilizationContext } from '../lib/useUtilizationContext';
import { UtilizationBattery } from './UtilizationBattery';
import { UtilizationModal } from './UtilizationModal';

/**
 * The battery and its modal, and the one place they meet.
 *
 * The reading and the clock come from <UtilizationProvider>, so the gear's
 * usage row reads the same ones: the refresh inside the modal moves the glyph
 * on the bar and the row alike. Whether the modal is open is the bar fold's
 * (lib/useBarFold.ts), because the row in the gear opens it too.
 *
 * While the battery is folded into the gear (below the battery line), the
 * battery is absent from the markup, and the modal stays drawn: it is not
 * portalled, so it cannot live inside the gear's hidden panel, and the row
 * there only sets the state that opens it.
 */
export function NavUtilization({ compact = false }: { compact?: boolean }) {
  const { reading, refresh, now } = useUtilizationContext();
  const { batteryFolded, usageOpen, setUsageOpen } = useBarFold();

  // The 204: no runner of mine has ever reported a reading. Nothing renders at
  // all - not the modal either, which is why this sits above both rather than
  // inside the battery alone.
  if (!hasBattery(reading)) return null;

  return (
    <>
      {!batteryFolded && (
        <UtilizationBattery reading={reading} now={now} onOpen={() => setUsageOpen(true)} compact={compact} />
      )}
      <UtilizationModal
        open={usageOpen}
        onClose={() => setUsageOpen(false)}
        reading={reading}
        now={now}
        onRefresh={refresh}
      />
    </>
  );
}
